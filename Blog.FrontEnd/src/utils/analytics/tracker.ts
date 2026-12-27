/**
 * 埋点核心运行时（可注入依赖、可单测）与全局单例出口。
 *
 * 职责：
 *   - 页面浏览状态机：pageReady → page_view；路由离开/pagehide → page_leave（一次）；
 *   - 30 秒同路径去重（sessionStorage）；
 *   - 首屏来源：仅首个 page_view 带外站 referrer 与 UTM；
 *   - 搜索 / 搜索点击 / 列表点击 / 外链点击事件构造与关联（searchId）；
 *   - 隐私闸门：SSR、DNT/GPC、webdriver、退出、登录态、私密路由；
 *   - 退出/恢复：本地标记 + 服务端 optout/optin 接口（credentials: same-origin）。
 *
 * 浏览器事件监听（路由、滚动、pagehide、点击委托）在 lifecycle.ts；
 * 视图/组件只调用本文件导出的 track* 包装函数，未安装（SSR）时自动 no-op。
 */

import type {
  PageLeaveReason,
  PostClickSource,
  SearchSource,
  TargetType,
  UtmParams,
} from './types.ts'
import { ANALYTICS_OPTIN_ENDPOINT, ANALYTICS_OPTOUT_ENDPOINT } from './types.ts'
import { createEventFactory } from './events.ts'
import { createUuid, normalizeUuid } from './ids.ts'
import {
  normalizePosition,
  normalizeResultCount,
  parseUtm,
  resolveExternalReferrer,
  sanitizeHost,
  sanitizePath,
  sanitizeSearchQuery,
  sanitizeText,
} from './sanitize.ts'
import { clampScrollPercent, computeDwellMs, computeScrollPercent } from './metrics.ts'
import {
  detectPrivacySignals,
  getBrowserCookieHeader,
  getBrowserLocalStorage,
  getBrowserSessionStorage,
  hasOptOutCookie,
  isBrowserEnvironment,
  isPrivateAnalyticsPath,
  isTrackingAllowed,
  readLocalOptOut,
  writeLocalOptOut,
} from './privacy.ts'
import type { BrowserPrivacySignals, PrivacySignals, StorageLike } from './privacy.ts'
import {
  PAGE_VIEW_DEDUPE_MS,
  readPageViewHistory,
  recordPageView,
  shouldEmitPageView,
  writePageViewHistory,
} from './dedupe.ts'
import { createAnalyticsTransport } from './transport.ts'
import type {
  AnalyticsTransport,
  AnalyticsTransportOptions,
  FetchLike,
} from './transport.ts'

export interface NavigationSnapshot {
  path: string
  routeName: string
  query?: Record<string, string>
}

/** 视图在数据/页面就绪后交给 tracker 的页面上下文 */
export interface PageReadyContext {
  routeName: string
  targetType: TargetType
  targetId?: string | null
  targetSlug?: string | null
  searchId?: string | null
}

/** PostListView URL 搜索的结果上下文，用于把列表点击关联到 searchId 与位次 */
export interface UrlSearchContext {
  searchId: string
  query: string
  resultCount: number
  keyword: string
  /** postId -> 1 起始的搜索结果位次 */
  positions: Record<string, number>
  path: string
  routeName: string
}

export interface SearchSubmitInput {
  searchId: string
  query: string
  resultCount: number
  source: SearchSource
}

export interface SearchResultClickInput {
  searchId: string
  postId: string
  position: number
  query: string
  resultCount: number
}

export interface PostClickInput {
  postId: string
  targetSlug?: string | null
  position?: number | null
}

export interface OptActionResult {
  /** 服务端接口是否成功（失败时本地标记仍生效） */
  ok: boolean
  /** 操作完成后的本地退出标记状态 */
  localOptOut: boolean
}

export interface AnalyticsPrivacyState {
  enabled: boolean
  /** 生效中的退出状态：本地标记或可读到的服务端退出 Cookie */
  optedOut: boolean
  localOptedOut: boolean
  /** 尽力读取到的服务端退出 Cookie（HttpOnly 时恒为 false） */
  serverOptOut: boolean
  dnt: boolean
  gpc: boolean
  webdriver: boolean
  authenticated: boolean
  privateRoute: boolean
  /** 当前页面此刻是否会被采集 */
  trackingActive: boolean
}

export interface AnalyticsTrackerOptions {
  enabled: boolean | (() => boolean)
  getNavigation: () => NavigationSnapshot
  isAuthenticated: () => boolean
  isBrowser?: () => boolean
  getPrivacySignals?: () => BrowserPrivacySignals
  getLocalStorage?: () => StorageLike | null
  getSessionStorage?: () => StorageLike | null
  getCookieHeader?: () => string
  isOptedOut?: () => boolean
  persistOptOut?: (optedOut: boolean) => void
  getReferrer?: () => string
  getLocationHref?: () => string
  getLocationSearch?: () => string
  getVisibility?: () => 'visible' | 'hidden'
  getScroll?: () => { y: number; scrollHeight: number; viewportHeight: number }
  now?: () => number
  newId?: () => string
  pageViewDedupeMs?: number
  /** 测试可注入 fake transport；不传则用 transportOptions 创建真实传输层 */
  transport?: AnalyticsTransport
  transportOptions?: Omit<AnalyticsTransportOptions, 'canSend'>
}

export interface AnalyticsTracker {
  pageReady(context: PageReadyContext): void
  trackSearchSubmit(input: SearchSubmitInput): void
  trackSearchResultClick(input: SearchResultClickInput): void
  trackPostClick(input: PostClickInput): void
  trackOutboundClick(input: { targetHost: string }): void
  setUrlSearchContext(context: UrlSearchContext | null): void
  handleRouteChange(): void
  handlePageHide(): void
  handlePageShowPersisted(): void
  handleVisibilityHidden(): void
  handleVisibilityVisible(): void
  handleScroll(): void
  optOut(): Promise<OptActionResult>
  optIn(): Promise<OptActionResult>
  getPrivacyState(): AnalyticsPrivacyState
  flush(): Promise<void>
}

interface ActiveView {
  viewId: string
  path: string
  routeName: string
  targetType: TargetType
  targetId?: string
  targetSlug?: string
  searchId?: string
  startedAt: number
  pausedMs: number
  hiddenAt: number | null
  maxScrollPercent: number
}

interface ReadySnapshot {
  context: PageReadyContext
  path: string
}

/** 根据当前路由推导“进入文章”的来源；搜索页命中 URL 搜索上下文时由调用方另行处理 */
export function derivePostClickFrom(nav: NavigationSnapshot): PostClickSource {
  const query = nav.query ?? {}
  switch (nav.routeName) {
    case 'home':
      return 'home'
    case 'archive':
      return 'archive'
    case 'collection-detail':
    case 'collection-list':
    case 'collections':
      return 'collection'
    case 'tags':
    case 'categories':
    case 'tag-detail':
    case 'category-detail':
      return 'taxonomy'
    case 'post-list':
      if ((query.tagId ?? '') || (query.categoryId ?? '')) return 'taxonomy'
      return 'post-list'
    default:
      return 'other'
  }
}

/**
 * 创建 tracker 实例。默认全局单例由 lifecycle 的 installAnalytics 安装；
 * 单测可直接创建实例并注入 fake transport / 时钟 / 导航。
 */
export function createAnalyticsTracker(options: AnalyticsTrackerOptions): AnalyticsTracker {
  const now = options.now ?? (() => Date.now())
  const newId = options.newId ?? createUuid
  const isBrowser = options.isBrowser ?? isBrowserEnvironment

  const getLocal = (): StorageLike | null =>
    options.getLocalStorage ? options.getLocalStorage() : getBrowserLocalStorage()
  const getSession = (): StorageLike | null =>
    options.getSessionStorage ? options.getSessionStorage() : getBrowserSessionStorage()
  const getCookieHeader = (): string =>
    options.getCookieHeader ? options.getCookieHeader() : getBrowserCookieHeader()
  const getPrivacySignals = (): BrowserPrivacySignals =>
    options.getPrivacySignals ? options.getPrivacySignals() : detectPrivacySignals()
  const isEnabled = (): boolean =>
    typeof options.enabled === 'function' ? options.enabled() : options.enabled

  const getNavigation = (): NavigationSnapshot => {
    const raw = options.getNavigation()
    return {
      path: sanitizePath(raw?.path ?? '/'),
      routeName: raw?.routeName || 'unknown',
      query: raw?.query,
    }
  }

  let optedOut = options.isOptedOut ? options.isOptedOut() : readLocalOptOut(getLocal())
  const persistOptOut = (value: boolean): void => {
    if (options.persistOptOut) options.persistOptOut(value)
    else writeLocalOptOut(value, getLocal())
  }

  const serverOptOut = (): boolean => hasOptOutCookie(getCookieHeader())
  const effectiveOptedOut = (): boolean => optedOut || serverOptOut()

  /** 传输层闸门：只判断全局停止条件（不含登录态与当前路由，避免吞掉刚产生的公开页离页事件） */
  const baseAllowed = (): boolean => {
    const signals = getPrivacySignals()
    const privacy: PrivacySignals = {
      enabled: isEnabled(),
      ssr: !isBrowser(),
      dnt: signals.dnt,
      gpc: signals.gpc,
      webdriver: signals.webdriver,
      optedOut: effectiveOptedOut(),
      authenticated: false,
      privateRoute: false,
    }
    return isTrackingAllowed(privacy)
  }

  /** 针对某个路径判断事件是否允许生成（登录态与私密路由按生成事件的页面判断） */
  const canTrackPath = (path: string): boolean => {
    if (!baseAllowed()) return false
    if (isPrivateAnalyticsPath(path)) return false
    if (options.isAuthenticated()) return false
    return true
  }

  const configuredTransport = options.transportOptions ?? {}
  const transport: AnalyticsTransport =
    options.transport ??
    createAnalyticsTransport({
      ...configuredTransport,
      canSend: baseAllowed,
    })

  const factory = createEventFactory({ now, newId })

  let activeView: ActiveView | null = null
  let pendingReady: ReadySnapshot | null = null
  let lastReady: ReadySnapshot | null = null
  let attributionConsumed = false
  let urlSearchContext: UrlSearchContext | null = null

  const readScrollPercent = (): number => {
    try {
      const scroll = options.getScroll?.()
      if (!scroll) return 0
      return computeScrollPercent(scroll.y, scroll.scrollHeight, scroll.viewportHeight)
    } catch {
      return 0
    }
  }

  const currentViewId = (path: string): string | null =>
    activeView && activeView.path === path ? activeView.viewId : null

  const createReadySnapshot = (
    context: PageReadyContext,
    nav: NavigationSnapshot,
  ): ReadySnapshot => ({
    context: {
      routeName: context.routeName || nav.routeName,
      targetType: context.targetType,
      targetId: normalizeUuid(context.targetId) ?? null,
      targetSlug: sanitizeText(context.targetSlug, 200) || null,
      searchId: normalizeUuid(context.searchId) ?? null,
    },
    path: nav.path,
  })

  const isSameReadyContext = (view: ActiveView, ready: ReadySnapshot): boolean =>
    view.routeName === ready.context.routeName &&
    view.targetType === ready.context.targetType &&
    (view.targetId ?? null) === (ready.context.targetId ?? null) &&
    (view.targetSlug ?? null) === (ready.context.targetSlug ?? null) &&
    (view.searchId ?? null) === (ready.context.searchId ?? null)

  /** 结束当前 page_view：按页面路径判断是否允许发送，再入队 page_leave */
  function endActiveView(
    reason: PageLeaveReason,
    endOptions: { flush?: 'normal' | 'unload' | false } = {},
  ): void {
    const view = activeView
    if (!view) return
    activeView = null
    if (!canTrackPath(view.path)) return
    const timestamp = now()
    const hiddenMs = view.hiddenAt !== null ? Math.max(0, timestamp - view.hiddenAt) : 0
    const dwellMs = computeDwellMs(view.startedAt, timestamp, view.pausedMs + hiddenMs)
    const event = factory.pageLeave({
      viewId: view.viewId,
      routeName: view.routeName,
      targetType: view.targetType,
      targetId: view.targetId ?? null,
      targetSlug: view.targetSlug ?? null,
      searchId: view.searchId ?? null,
      path: view.path,
      dwellMs,
      maxScrollPercent: clampScrollPercent(view.maxScrollPercent),
      reason,
    })
    transport.enqueue(event)
    if (endOptions.flush === 'unload') void transport.flush({ unload: true })
    else if (endOptions.flush === 'normal') void transport.flush()
  }

  function startView(ready: ReadySnapshot): void {
    const path = ready.path
    if (!canTrackPath(path)) return
    if (activeView && activeView.path === path && isSameReadyContext(activeView, ready)) return

    const timestamp = now()

    // 首屏归因：只采集一次；即使首屏因去重被跳过也不再带给后续页面
    let referrer: string | undefined
    let utm: UtmParams | undefined
    if (!attributionConsumed) {
      attributionConsumed = true
      const currentHref = options.getLocationHref?.() ?? ''
      const rawReferrer = options.getReferrer?.() ?? ''
      referrer = resolveExternalReferrer(rawReferrer, currentHref)
      utm = parseUtm(options.getLocationSearch?.() ?? '')
    }

    const windowMs = options.pageViewDedupeMs ?? PAGE_VIEW_DEDUPE_MS
    const history = readPageViewHistory(getSession())
    if (!shouldEmitPageView(history, path, timestamp, windowMs)) return

    if (activeView) endActiveView('route', { flush: 'normal' })

    const view: ActiveView = {
      viewId: newId(),
      path,
      routeName: ready.context.routeName,
      targetType: ready.context.targetType,
      targetId: ready.context.targetId ?? undefined,
      targetSlug: ready.context.targetSlug ?? undefined,
      searchId: ready.context.searchId ?? undefined,
      startedAt: timestamp,
      pausedMs: 0,
      hiddenAt: null,
      maxScrollPercent: readScrollPercent(),
    }

    writePageViewHistory(recordPageView(history, path, timestamp, windowMs), getSession())

    const event = factory.pageView({
      viewId: view.viewId,
      routeName: view.routeName,
      targetType: view.targetType,
      targetId: view.targetId ?? null,
      targetSlug: view.targetSlug ?? null,
      searchId: view.searchId ?? null,
      path,
      referrer: referrer ?? null,
      utm: utm ?? null,
    })
    activeView = view
    transport.enqueue(event)
  }

  function pageReady(context: PageReadyContext): void {
    const nav = getNavigation()
    const ready = createReadySnapshot(context, nav)
    lastReady = ready
    if (!canTrackPath(ready.path)) return
    if (options.getVisibility?.() === 'hidden') {
      pendingReady = ready
      return
    }
    pendingReady = null
    startView(ready)
  }

  function handleRouteChange(): void {
    urlSearchContext = null
    pendingReady = null
    if (activeView) endActiveView('route', { flush: 'normal' })
  }

  function handlePageHide(): void {
    pendingReady = null
    if (activeView) endActiveView('pagehide')
    void transport.flush({ unload: true })
  }

  function handlePageShowPersisted(): void {
    // bfcache 恢复：pagehide 已结束旧 view；重置后按当前页面重新开 view（仍受 30s 去重约束）
    activeView = null
    pendingReady = null
    if (!lastReady || !canTrackPath(lastReady.path)) return
    const nav = getNavigation()
    if (nav.path !== lastReady.path || nav.routeName !== lastReady.context.routeName) return
    if (options.getVisibility?.() === 'hidden') {
      pendingReady = lastReady
      return
    }
    startView(lastReady)
  }

  function handleVisibilityHidden(): void {
    if (activeView && activeView.hiddenAt === null) activeView.hiddenAt = now()
    void transport.flush()
  }

  function handleVisibilityVisible(): void {
    const timestamp = now()
    if (activeView && activeView.hiddenAt !== null) {
      activeView.pausedMs += Math.max(0, timestamp - activeView.hiddenAt)
      activeView.hiddenAt = null
    }
    if (pendingReady) {
      const ready = pendingReady
      pendingReady = null
      const nav = getNavigation()
      if (
        canTrackPath(ready.path) &&
        nav.path === ready.path &&
        nav.routeName === ready.context.routeName
      ) {
        startView(ready)
      }
    }
  }

  function handleScroll(): void {
    if (!activeView) return
    const percent = readScrollPercent()
    if (percent > activeView.maxScrollPercent) activeView.maxScrollPercent = percent
  }

  function setUrlSearchContext(context: UrlSearchContext | null): void {
    if (!context) {
      urlSearchContext = null
      return
    }
    const searchId = normalizeUuid(context.searchId)
    if (!searchId) {
      urlSearchContext = null
      return
    }
    const positions: Record<string, number> = {}
    for (const [rawId, rawPosition] of Object.entries(context.positions ?? {})) {
      const postId = normalizeUuid(rawId)
      const position = normalizePosition(rawPosition)
      if (postId && position) positions[postId] = position
    }
    urlSearchContext = {
      searchId,
      query: sanitizeSearchQuery(context.query),
      resultCount: normalizeResultCount(context.resultCount),
      keyword: sanitizeSearchQuery(context.keyword),
      positions,
      path: sanitizePath(context.path),
      routeName: context.routeName || 'post-list',
    }
  }

  function trackSearchSubmit(input: SearchSubmitInput): void {
    const searchId = normalizeUuid(input.searchId)
    if (!searchId) return
    const nav = getNavigation()
    if (!canTrackPath(nav.path)) return
    transport.enqueue(
      factory.searchSubmit({
        searchId,
        query: input.query,
        resultCount: input.resultCount,
        source: input.source,
        routeName: nav.routeName,
        targetType: 'search',
        path: nav.path,
        viewId: currentViewId(nav.path),
      }),
    )
  }

  function trackSearchResultClick(input: SearchResultClickInput): void {
    const searchId = normalizeUuid(input.searchId)
    const postId = normalizeUuid(input.postId)
    if (!searchId || !postId) return
    const nav = getNavigation()
    if (!canTrackPath(nav.path)) return
    transport.enqueue(
      factory.searchResultClick({
        searchId,
        postId,
        position: input.position,
        query: input.query,
        resultCount: input.resultCount,
        routeName: nav.routeName,
        targetType: 'post',
        targetId: postId,
        path: nav.path,
        viewId: currentViewId(nav.path),
      }),
    )
  }

  function trackPostClick(input: PostClickInput): void {
    const postId = normalizeUuid(input.postId)
    if (!postId) return
    const nav = getNavigation()
    if (!canTrackPath(nav.path)) return

    const context = urlSearchContext
    if (
      context &&
      context.path === nav.path &&
      context.routeName === nav.routeName &&
      context.keyword === sanitizeSearchQuery(nav.query?.keyword ?? '')
    ) {
      const position = context.positions[postId]
      if (position) {
        transport.enqueue(
          factory.searchResultClick({
            searchId: context.searchId,
            postId,
            position,
            query: context.query,
            resultCount: context.resultCount,
            routeName: nav.routeName,
            targetType: 'post',
            targetId: postId,
            targetSlug: input.targetSlug ?? null,
            path: nav.path,
            viewId: currentViewId(nav.path),
          }),
        )
        return
      }
    }

    transport.enqueue(
      factory.postClick({
        postId,
        from: derivePostClickFrom(nav),
        position: input.position ?? null,
        routeName: nav.routeName,
        targetType: 'post',
        targetId: postId,
        targetSlug: input.targetSlug ?? null,
        path: nav.path,
        viewId: currentViewId(nav.path),
      }),
    )
  }

  function trackOutboundClick(input: { targetHost: string }): void {
    const host = sanitizeHost(input.targetHost)
    if (!host) return
    const nav = getNavigation()
    if (!canTrackPath(nav.path)) return
    transport.enqueue(
      factory.outboundClick({
        targetHost: host,
        fromPath: nav.path,
        routeName: nav.routeName,
        targetType: 'other',
        path: nav.path,
        viewId: currentViewId(nav.path),
      }),
    )
  }

  function resolveFetch(): FetchLike | null {
    const configured = options.transportOptions?.fetchImpl
    if (configured !== undefined) return configured
    return typeof fetch === 'function' ? (fetch.bind(globalThis) as FetchLike) : null
  }

  async function postPreference(action: 'optout' | 'optin'): Promise<boolean> {
    const fetchFn = resolveFetch()
    if (!fetchFn) return false
    const endpoint = action === 'optout' ? ANALYTICS_OPTOUT_ENDPOINT : ANALYTICS_OPTIN_ENDPOINT
    try {
      const res = await fetchFn(endpoint, {
        method: 'POST',
        credentials: 'same-origin',
        keepalive: true,
      })
      return Boolean(res && res.ok)
    } catch {
      return false
    }
  }

  async function optOut(): Promise<OptActionResult> {
    optedOut = true
    persistOptOut(true)
    // 立即停止：丢弃当前 view（不再发 page_leave）、清空未发送队列与搜索上下文
    activeView = null
    pendingReady = null
    urlSearchContext = null
    transport.clear()
    const ok = await postPreference('optout')
    return { ok, localOptOut: true }
  }

  async function optIn(): Promise<OptActionResult> {
    const ok = await postPreference('optin')
    if (!ok) {
      return { ok: false, localOptOut: optedOut }
    }
    optedOut = false
    persistOptOut(false)
    // 若用户停在公开页（如隐私页）且之前被退出拦截，恢复后按当前页面重新开 view
    if (lastReady && canTrackPath(lastReady.path)) {
      const nav = getNavigation()
      if (nav.path === lastReady.path && nav.routeName === lastReady.context.routeName) {
        if (options.getVisibility?.() === 'hidden') pendingReady = lastReady
        else startView(lastReady)
      }
    }
    return { ok: true, localOptOut: false }
  }

  return {
    pageReady,
    trackSearchSubmit,
    trackSearchResultClick,
    trackPostClick,
    trackOutboundClick,
    setUrlSearchContext,
    handleRouteChange,
    handlePageHide,
    handlePageShowPersisted,
    handleVisibilityHidden,
    handleVisibilityVisible,
    handleScroll,
    optOut,
    optIn,
    getPrivacyState(): AnalyticsPrivacyState {
      const signals = getPrivacySignals()
      const nav = getNavigation()
      const local = optedOut
      const server = serverOptOut()
      const effective = local || server
      return {
        enabled: isEnabled(),
        optedOut: effective,
        localOptedOut: local,
        serverOptOut: server,
        dnt: signals.dnt,
        gpc: signals.gpc,
        webdriver: signals.webdriver,
        authenticated: options.isAuthenticated(),
        privateRoute: isPrivateAnalyticsPath(nav.path),
        trackingActive: canTrackPath(nav.path),
      }
    },
    flush: () => transport.flush(),
  }
}

/* ------------------------------------------------------------------ 全局单例出口 */

let activeTracker: AnalyticsTracker | null = null

export function setActiveAnalyticsTracker(tracker: AnalyticsTracker | null): void {
  activeTracker = tracker
}

export function getActiveAnalyticsTracker(): AnalyticsTracker | null {
  return activeTracker
}

/** 页面数据/页面就绪后调用（各公开视图控制器） */
export function trackPageReady(context: PageReadyContext): void {
  activeTracker?.pageReady(context)
}

/** 搜索执行成功时调用（SearchModal / PostListView）；同一 searchId 只应调用一次 */
export function trackSearchSubmit(input: SearchSubmitInput): void {
  activeTracker?.trackSearchSubmit(input)
}

/** 搜索结果点击时调用（SearchModal，或通过 URL 搜索上下文由点击委托触发） */
export function trackSearchResultClick(input: SearchResultClickInput): void {
  activeTracker?.trackSearchResultClick(input)
}

export function trackPostClick(input: PostClickInput): void {
  activeTracker?.trackPostClick(input)
}

export function trackOutboundClick(input: { targetHost: string }): void {
  activeTracker?.trackOutboundClick(input)
}

/** PostListView 注册当前 URL 搜索结果上下文（用于点击时关联 searchId 与位次） */
export function setUrlSearchContext(context: UrlSearchContext | null): void {
  activeTracker?.setUrlSearchContext(context)
}

export function clearUrlSearchContext(): void {
  activeTracker?.setUrlSearchContext(null)
}

function fallbackPrivacyState(): AnalyticsPrivacyState {
  const signals = detectPrivacySignals()
  const local = readLocalOptOut()
  return {
    enabled: false,
    optedOut: local,
    localOptedOut: local,
    serverOptOut: false,
    dnt: signals.dnt,
    gpc: signals.gpc,
    webdriver: signals.webdriver,
    authenticated: false,
    privateRoute: false,
    trackingActive: false,
  }
}

export function getAnalyticsPrivacyState(): AnalyticsPrivacyState {
  return activeTracker ? activeTracker.getPrivacyState() : fallbackPrivacyState()
}

export async function optOutAnalytics(): Promise<OptActionResult> {
  if (activeTracker) return activeTracker.optOut()
  writeLocalOptOut(true)
  return { ok: false, localOptOut: true }
}

export async function optInAnalytics(): Promise<OptActionResult> {
  if (activeTracker) return activeTracker.optIn()
  return { ok: false, localOptOut: readLocalOptOut() }
}
