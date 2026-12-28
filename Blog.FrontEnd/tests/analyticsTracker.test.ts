import { test } from 'node:test'
import assert from 'node:assert/strict'
import {
  createAnalyticsTracker,
  derivePostClickFrom,
} from '../src/utils/analytics/tracker.ts'
import type {
  AnalyticsTracker,
  NavigationSnapshot,
} from '../src/utils/analytics/tracker.ts'
import { LOCAL_OPTOUT_KEY } from '../src/utils/analytics/privacy.ts'
import type {
  BrowserPrivacySignals,
  StorageLike,
} from '../src/utils/analytics/privacy.ts'
import type {
  AnalyticsTransport,
  FetchLike,
} from '../src/utils/analytics/transport.ts'
import type {
  AnalyticsEvent,
  PageLeaveEvent,
  PageViewEvent,
  PostClickEvent,
  SearchResultClickEvent,
  SearchSubmitEvent,
} from '../src/utils/analytics/types.ts'

function uuid(n: number): string {
  return `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`
}

function memoryStorage(): StorageLike {
  const data = new Map<string, string>()
  return {
    getItem: (key) => data.get(key) ?? null,
    setItem: (key, value) => {
      data.set(key, value)
    },
    removeItem: (key) => {
      data.delete(key)
    },
  }
}

interface RecordedTransport {
  transport: AnalyticsTransport
  events: AnalyticsEvent[]
  flushCalls: Array<{ unload?: boolean } | undefined>
  clearCalls: () => number
}

function createRecordedTransport(): RecordedTransport {
  const events: AnalyticsEvent[] = []
  const queue: AnalyticsEvent[] = []
  const flushCalls: Array<{ unload?: boolean } | undefined> = []
  let clearCalls = 0
  const transport: AnalyticsTransport = {
    enqueue(event) {
      queue.push(event)
      events.push(event)
    },
    async flush(options) {
      flushCalls.push(options)
    },
    clear() {
      clearCalls++
      queue.length = 0
    },
    size: () => queue.length,
  }
  return { transport, events, flushCalls, clearCalls: () => clearCalls }
}

interface HarnessState {
  nav: NavigationSnapshot
  auth: boolean
  dnt: boolean
  gpc: boolean
  webdriver: boolean
  visible: 'visible' | 'hidden'
  referrer: string
  href: string
  search: string
  scroll: { y: number; scrollHeight: number; viewportHeight: number }
  cookie: string
  clock: number
  enabled: boolean
}

interface HarnessOptions extends Partial<HarnessState> {
  initialOptOut?: boolean
  fetchImpl?: FetchLike | null
}

function createHarness(options: HarnessOptions = {}) {
  const { initialOptOut, fetchImpl: customFetch, ...overrides } = options
  const state: HarnessState = {
    nav: { path: '/', routeName: 'home', query: {} },
    auth: false,
    dnt: false,
    gpc: false,
    webdriver: false,
    visible: 'visible',
    referrer: '',
    href: 'https://www.kkynet.site/',
    search: '',
    scroll: { y: 0, scrollHeight: 1000, viewportHeight: 500 },
    cookie: '',
    clock: 1_000_000,
    enabled: true,
    ...overrides,
  }

  const local = memoryStorage()
  const session = memoryStorage()
  if (initialOptOut) local.setItem(LOCAL_OPTOUT_KEY, '1')

  const fetchCalls: Array<{ url: string; init?: RequestInit }> = []
  const fetchImpl: FetchLike =
    customFetch !== undefined
      ? (customFetch as FetchLike)
      : async (url, init) => {
          fetchCalls.push({ url, init })
          return { ok: true, status: 200 }
        }

  const recorded = createRecordedTransport()
  let idCounter = 0
  const tracker: AnalyticsTracker = createAnalyticsTracker({
    enabled: () => state.enabled,
    isBrowser: () => true,
    getNavigation: () => state.nav,
    isAuthenticated: () => state.auth,
    getPrivacySignals: (): BrowserPrivacySignals => ({
      dnt: state.dnt,
      gpc: state.gpc,
      webdriver: state.webdriver,
    }),
    getLocalStorage: () => local,
    getSessionStorage: () => session,
    getCookieHeader: () => state.cookie,
    getReferrer: () => state.referrer,
    getLocationHref: () => state.href,
    getLocationSearch: () => state.search,
    getVisibility: () => state.visible,
    getScroll: () => state.scroll,
    now: () => state.clock,
    newId: () => uuid(++idCounter),
    transport: recorded.transport,
    transportOptions: { fetchImpl },
  })

  return { tracker, state, local, session, fetchCalls, recorded }
}

// ---------------------------------------------------------------- page_view / page_leave

test('首屏 page_view 带外站 referrer 与 UTM；后续页面不再携带来源', () => {
  const h = createHarness({
    referrer: 'https://www.google.com/search?q=secret#frag',
    href: 'https://www.kkynet.site/',
    search: '?utm_source=newsletter&utm_medium=email',
  })

  h.tracker.pageReady({ routeName: 'home', targetType: 'home' })
  assert.equal(h.recorded.events.length, 1)
  const pv = h.recorded.events[0] as PageViewEvent
  assert.equal(pv.eventType, 'page_view')
  assert.equal(pv.path, '/')
  assert.equal(pv.routeName, 'home')
  assert.equal(pv.targetType, 'home')
  assert.equal(pv.referrer, 'https://www.google.com/search')
  assert.deepEqual(pv.utm, { source: 'newsletter', medium: 'email' })
  assert.match(pv.viewId, /^[0-9a-f-]{36}$/)

  // 同一页面数据再次 ready（watcher 重入/重复调用）不重复上报
  h.tracker.pageReady({ routeName: 'home', targetType: 'home' })
  assert.equal(h.recorded.events.length, 1)

  // 路由离开：page_leave 与 page_view 用同一 viewId，dwell 按时间计算，flush 立即尝试
  h.state.clock += 5_000
  h.state.nav = { path: '/tags', routeName: 'tags', query: {} }
  h.tracker.handleRouteChange()
  assert.equal(h.recorded.events.length, 2)
  const leave = h.recorded.events[1] as PageLeaveEvent
  assert.equal(leave.eventType, 'page_leave')
  assert.equal(leave.reason, 'route')
  assert.equal(leave.viewId, pv.viewId)
  assert.equal(leave.dwellMs, 5_000)
  assert.equal(leave.maxScrollPercent, 0)
  assert.equal(leave.path, '/')
  assert.equal('referrer' in leave, false)
  assert.equal(h.recorded.flushCalls.length, 1)

  // 新页面：新 viewId，且不再带首屏 referrer/UTM
  h.state.clock += 1_000
  h.tracker.pageReady({ routeName: 'tags', targetType: 'tag' })
  const pv2 = h.recorded.events[2] as PageViewEvent
  assert.equal(pv2.eventType, 'page_view')
  assert.equal(pv2.path, '/tags')
  assert.equal(pv2.targetType, 'tag')
  assert.notEqual(pv2.viewId, pv.viewId)
  assert.equal('referrer' in pv2, false)
  assert.equal('utm' in pv2, false)
})

test('站内 referrer 不作为首屏来源；UTM 只取首屏', () => {
  const h = createHarness({
    referrer: 'https://www.kkynet.site/post/1',
    search: '?utm_campaign=launch',
  })
  h.tracker.pageReady({ routeName: 'home', targetType: 'home' })
  const pv = h.recorded.events[0] as PageViewEvent
  assert.equal('referrer' in pv, false)
  assert.deepEqual(pv.utm, { campaign: 'launch' })
})

test('同一标签页 30 秒内同一路径去重；超过 30 秒可重新计数', () => {
  const h = createHarness()
  h.tracker.pageReady({ routeName: 'home', targetType: 'home' })

  h.state.clock += 5_000
  h.state.nav = { path: '/tags', routeName: 'tags', query: {} }
  h.tracker.handleRouteChange()
  h.tracker.pageReady({ routeName: 'tags', targetType: 'tag' })

  h.state.clock += 1_000
  h.state.nav = { path: '/', routeName: 'home', query: {} }
  h.tracker.handleRouteChange()
  h.tracker.pageReady({ routeName: 'home', targetType: 'home' })

  const pageViews = () => h.recorded.events.filter((event) => event.eventType === 'page_view')
  assert.equal(pageViews().length, 2) // 第二次回到 / 在 30 秒内，被去重

  // 从第一次 / 的 page_view 起超过 30 秒，再次就绪即可重新计数
  h.state.clock = 1_030_000
  h.tracker.pageReady({ routeName: 'home', targetType: 'home' })
  assert.equal(pageViews().length, 3)
  assert.equal(pageViews()[2]!.path, '/')
})

test('页面隐藏时延迟 page_view；dwell 不包含后台时间；滚动取最大值', () => {
  const h = createHarness({ visible: 'hidden' })
  h.tracker.pageReady({ routeName: 'home', targetType: 'home' })
  assert.equal(h.recorded.events.length, 0)

  h.state.visible = 'visible'
  h.tracker.handleVisibilityVisible()
  assert.equal(h.recorded.events.length, 1)
  const pv = h.recorded.events[0] as PageViewEvent

  h.state.scroll = { y: 250, scrollHeight: 1000, viewportHeight: 500 }
  h.tracker.handleScroll()
  h.state.scroll = { y: 500, scrollHeight: 1000, viewportHeight: 500 }
  h.tracker.handleScroll()
  h.state.scroll = { y: 400, scrollHeight: 1000, viewportHeight: 500 }
  h.tracker.handleScroll()

  h.state.clock += 1_000
  h.state.visible = 'hidden'
  h.tracker.handleVisibilityHidden()
  assert.equal(h.recorded.flushCalls.length, 1)

  h.state.clock += 10_000
  h.state.visible = 'visible'
  h.tracker.handleVisibilityVisible()

  h.state.clock += 2_000
  h.state.nav = { path: '/tags', routeName: 'tags', query: {} }
  h.tracker.handleRouteChange()

  const leave = h.recorded.events.find((event) => event.eventType === 'page_leave') as PageLeaveEvent
  assert.equal(leave.reason, 'route')
  assert.equal(leave.viewId, pv.viewId)
  assert.equal(leave.dwellMs, 3_000) // 隐藏的 10 秒不计入停留
  assert.equal(leave.maxScrollPercent, 100)
})

test('pagehide 发送 page_leave 并卸载 flush；bfcache 恢复重置并按去重规则重开 view', () => {
  const h = createHarness()
  h.tracker.pageReady({ routeName: 'home', targetType: 'home' })
  const first = h.recorded.events[0] as PageViewEvent

  h.state.scroll = { y: 250, scrollHeight: 1000, viewportHeight: 500 }
  h.tracker.handleScroll()
  h.state.clock += 4_000
  h.tracker.handlePageHide()

  const leave = h.recorded.events[1] as PageLeaveEvent
  assert.equal(leave.eventType, 'page_leave')
  assert.equal(leave.reason, 'pagehide')
  assert.equal(leave.dwellMs, 4_000)
  assert.equal(leave.maxScrollPercent, 50)
  assert.deepEqual(h.recorded.flushCalls.at(-1), { unload: true })

  // 30 秒内恢复：按去重规则不重复发 page_view
  h.state.clock += 5_000
  h.tracker.handlePageShowPersisted()
  assert.equal(
    h.recorded.events.filter((event) => event.eventType === 'page_view').length,
    1,
  )

  // 超过 30 秒后再次恢复：重置状态并开新 view（新 viewId）
  h.state.clock = 1_031_000
  h.tracker.handlePageShowPersisted()
  const pageViews = h.recorded.events.filter((event) => event.eventType === 'page_view')
  assert.equal(pageViews.length, 2)
  const restored = pageViews[1] as PageViewEvent
  assert.notEqual(restored.viewId, first.viewId)
  assert.equal(restored.path, '/')
})

// ---------------------------------------------------------------- 隐私闸门

test('DNT / GPC / webdriver / 登录态 / 私密路由均不采集', () => {
  const cases: Array<{ name: string; setup: (h: ReturnType<typeof createHarness>) => void }> = [
    { name: 'DNT', setup: (h) => (h.state.dnt = true) },
    { name: 'GPC', setup: (h) => (h.state.gpc = true) },
    { name: 'webdriver', setup: (h) => (h.state.webdriver = true) },
    { name: '登录态', setup: (h) => (h.state.auth = true) },
    {
      name: '私密路由',
      setup: (h) => (h.state.nav = { path: '/admin/posts', routeName: 'admin-posts', query: {} }),
    },
    { name: '关闭开关', setup: (h) => (h.state.enabled = false) },
  ]

  for (const item of cases) {
    const h = createHarness()
    item.setup(h)
    h.tracker.pageReady({ routeName: 'home', targetType: 'home' })
    h.tracker.trackSearchSubmit({
      searchId: uuid(700),
      query: 'secret',
      resultCount: 1,
      source: 'search-modal',
    })
    h.tracker.trackPostClick({ postId: uuid(701) })
    h.tracker.trackOutboundClick({ targetHost: 'example.com' })
    assert.equal(h.recorded.events.length, 0, `${item.name} 应阻止所有事件`)
  }
})

test('本地退出标记 / 可见的服务端退出 Cookie 会阻止采集并反映在状态里', () => {
  const localOut = createHarness({ initialOptOut: true })
  localOut.tracker.pageReady({ routeName: 'home', targetType: 'home' })
  assert.equal(localOut.recorded.events.length, 0)
  const state1 = localOut.tracker.getPrivacyState()
  assert.equal(state1.optedOut, true)
  assert.equal(state1.localOptedOut, true)
  assert.equal(state1.trackingActive, false)

  const cookieOut = createHarness({ cookie: 'a=1; blog_optout=1' })
  cookieOut.tracker.pageReady({ routeName: 'home', targetType: 'home' })
  assert.equal(cookieOut.recorded.events.length, 0)
  const state2 = cookieOut.tracker.getPrivacyState()
  assert.equal(state2.serverOptOut, true)
  assert.equal(state2.optedOut, true)
  assert.equal(state2.trackingActive, false)
})

// ---------------------------------------------------------------- 搜索 / 点击

test('弹窗搜索：search_submit 与 search_result_click 共用 searchId，并带当前 viewId', () => {
  const h = createHarness()
  h.tracker.pageReady({ routeName: 'home', targetType: 'home' })
  const viewId = (h.recorded.events[0] as PageViewEvent).viewId
  const searchId = uuid(801)
  const postId = uuid(802)

  h.tracker.trackSearchSubmit({
    searchId,
    query: '  vue\nrouter  ',
    resultCount: 5,
    source: 'search-modal',
  })
  const submit = h.recorded.events.at(-1) as SearchSubmitEvent
  assert.equal(submit.eventType, 'search_submit')
  assert.equal(submit.searchId, searchId)
  assert.equal(submit.query, 'vue router')
  assert.equal(submit.resultCount, 5)
  assert.equal(submit.source, 'search-modal')
  assert.equal(submit.targetType, 'search')
  assert.equal(submit.viewId, viewId)
  assert.equal(submit.path, '/')

  h.tracker.trackSearchResultClick({
    searchId,
    postId,
    position: 2,
    query: 'vue router',
    resultCount: 5,
  })
  const click = h.recorded.events.at(-1) as SearchResultClickEvent
  assert.equal(click.eventType, 'search_result_click')
  assert.equal(click.searchId, searchId)
  assert.equal(click.postId, postId)
  assert.equal(click.targetId, postId)
  assert.equal(click.position, 2)
  assert.equal(click.query, 'vue router')
  assert.equal(click.resultCount, 5)
  assert.equal(click.viewId, viewId)
})

test('列表点击 / URL 搜索结果点击 / 外链点击', () => {
  const h = createHarness()
  h.tracker.pageReady({ routeName: 'home', targetType: 'home' })
  const viewId = (h.recorded.events[0] as PageViewEvent).viewId

  const postId = uuid(901)
  h.tracker.trackPostClick({ postId, targetSlug: 'hello-world' })
  const postClick = h.recorded.events.at(-1) as PostClickEvent
  assert.equal(postClick.eventType, 'post_click')
  assert.equal(postClick.postId, postId)
  assert.equal(postClick.targetId, postId)
  assert.equal(postClick.targetSlug, 'hello-world')
  assert.equal(postClick.from, 'home')
  assert.equal(postClick.viewId, viewId)
  assert.equal('position' in postClick, false)

  h.tracker.trackOutboundClick({ targetHost: 'Example.COM.' })
  const outbound = h.recorded.events.at(-1) as AnalyticsEvent & {
    eventType: 'outbound_click'
    targetHost: string
    fromPath: string
  }
  assert.equal(outbound.eventType, 'outbound_click')
  assert.equal(outbound.targetHost, 'example.com')
  assert.equal(outbound.fromPath, '/')
  assert.equal(outbound.path, '/')
  assert.equal(outbound.viewId, viewId)

  // 进入 URL 搜索页
  h.state.clock += 1_000
  h.state.nav = { path: '/posts', routeName: 'post-list', query: { keyword: 'vue' } }
  h.tracker.handleRouteChange()
  const urlSearchId = uuid(902)
  h.tracker.pageReady({ routeName: 'post-list', targetType: 'search', searchId: urlSearchId })
  const searchView = h.recorded.events
    .filter((event) => event.eventType === 'page_view')
    .at(-1) as PageViewEvent
  assert.equal(searchView.path, '/posts')
  assert.equal(searchView.targetType, 'search')
  assert.equal(searchView.searchId, urlSearchId)

  h.tracker.setUrlSearchContext({
    searchId: urlSearchId,
    query: 'vue',
    resultCount: 3,
    keyword: 'vue',
    positions: { [postId]: 3 },
    path: '/posts',
    routeName: 'post-list',
  })
  h.tracker.trackSearchSubmit({
    searchId: urlSearchId,
    query: 'vue',
    resultCount: 3,
    source: 'url-query',
  })
  const urlSubmit = h.recorded.events.at(-1) as SearchSubmitEvent
  assert.equal(urlSubmit.searchId, urlSearchId)
  assert.equal(urlSubmit.source, 'url-query')
  assert.equal(urlSubmit.path, '/posts')
  assert.equal(urlSubmit.viewId, searchView.viewId)

  h.tracker.trackPostClick({ postId })
  const urlClick = h.recorded.events.at(-1) as SearchResultClickEvent
  assert.equal(urlClick.eventType, 'search_result_click')
  assert.equal(urlClick.searchId, urlSearchId)
  assert.equal(urlClick.position, 3)
  assert.equal(urlClick.query, 'vue')
  assert.equal(urlClick.resultCount, 3)
  assert.equal(urlClick.path, '/posts')
  assert.equal(urlClick.routeName, 'post-list')
  assert.equal(urlClick.viewId, searchView.viewId)

  // 搜索结果上下文里没有的 post 仍按普通 post_click 处理
  const otherPostId = uuid(903)
  h.tracker.trackPostClick({ postId: otherPostId })
  const fallback = h.recorded.events.at(-1) as PostClickEvent
  assert.equal(fallback.eventType, 'post_click')
  assert.equal(fallback.from, 'post-list')
  assert.equal(fallback.postId, otherPostId)
})

test('路由来源映射：home/post-list/taxonomy/collection/archive/other', () => {
  assert.equal(derivePostClickFrom({ path: '/', routeName: 'home' }), 'home')
  assert.equal(derivePostClickFrom({ path: '/posts', routeName: 'post-list', query: {} }), 'post-list')
  assert.equal(
    derivePostClickFrom({ path: '/posts', routeName: 'post-list', query: { tagId: 't' } }),
    'taxonomy',
  )
  assert.equal(
    derivePostClickFrom({ path: '/posts', routeName: 'post-list', query: { categoryId: 'c' } }),
    'taxonomy',
  )
  assert.equal(derivePostClickFrom({ path: '/archive', routeName: 'archive' }), 'archive')
  assert.equal(
    derivePostClickFrom({ path: '/tags/vue', routeName: 'tag-detail' }),
    'taxonomy',
  )
  assert.equal(
    derivePostClickFrom({ path: '/categories/backend', routeName: 'category-detail' }),
    'taxonomy',
  )
  assert.equal(
    derivePostClickFrom({ path: '/collections/hello', routeName: 'collection-detail' }),
    'collection',
  )
  assert.equal(derivePostClickFrom({ path: '/collections', routeName: 'collections' }), 'collection')
  assert.equal(derivePostClickFrom({ path: '/privacy', routeName: 'privacy' }), 'other')
})

// ---------------------------------------------------------------- 退出 / 恢复

test('退出：本地标记立即生效、清空队列、调用 optout 接口；恢复后重新开启当前页', async () => {
  const h = createHarness()
  h.tracker.pageReady({ routeName: 'home', targetType: 'home' })
  assert.equal(h.recorded.events.length, 1)

  const outResult = await h.tracker.optOut()
  assert.deepEqual(outResult, { ok: true, localOptOut: true })
  assert.equal(h.local.getItem(LOCAL_OPTOUT_KEY), '1')
  assert.equal(h.recorded.clearCalls(), 1)
  assert.equal(h.fetchCalls.length, 1)
  assert.equal(h.fetchCalls[0]!.url, '/api/analytics/optout')
  assert.equal(h.fetchCalls[0]!.init?.method, 'POST')
  assert.equal(h.fetchCalls[0]!.init?.credentials, 'same-origin')

  // 退出后任何事件都不再生成
  h.tracker.pageReady({ routeName: 'home', targetType: 'home' })
  h.tracker.trackSearchSubmit({
    searchId: uuid(1001),
    query: 'x',
    resultCount: 1,
    source: 'search-modal',
  })
  h.tracker.trackPostClick({ postId: uuid(1002) })
  h.tracker.trackOutboundClick({ targetHost: 'example.com' })
  assert.equal(h.recorded.events.length, 1)
  assert.equal(h.tracker.getPrivacyState().optedOut, true)
  assert.equal(h.tracker.getPrivacyState().localOptedOut, true)
  assert.equal(h.tracker.getPrivacyState().trackingActive, false)

  // 进入隐私页（退出状态下被拦截，但记住 lastReady 以便恢复后开 view）
  h.state.nav = { path: '/privacy', routeName: 'privacy', query: {} }
  h.tracker.handleRouteChange()
  h.tracker.pageReady({ routeName: 'privacy', targetType: 'other' })
  assert.equal(h.recorded.events.length, 1)

  const inResult = await h.tracker.optIn()
  assert.deepEqual(inResult, { ok: true, localOptOut: false })
  assert.equal(h.local.getItem(LOCAL_OPTOUT_KEY), null)
  assert.equal(h.fetchCalls.length, 2)
  assert.equal(h.fetchCalls[1]!.url, '/api/analytics/optin')
  assert.equal(h.fetchCalls[1]!.init?.credentials, 'same-origin')

  // 恢复后当前公开页重新开始统计
  const resumed = h.recorded.events.at(-1) as PageViewEvent
  assert.equal(resumed.eventType, 'page_view')
  assert.equal(resumed.path, '/privacy')
  assert.equal(resumed.routeName, 'privacy')
  assert.equal(h.tracker.getPrivacyState().optedOut, false)
  assert.equal(h.tracker.getPrivacyState().trackingActive, true)
})

test('退出接口失败仍设置本地标记；恢复接口失败保持退出状态', async () => {
  const h1 = createHarness({
    fetchImpl: async () => {
      throw new Error('offline')
    },
  })
  h1.tracker.pageReady({ routeName: 'home', targetType: 'home' })
  const outResult = await h1.tracker.optOut()
  assert.deepEqual(outResult, { ok: false, localOptOut: true })
  assert.equal(h1.local.getItem(LOCAL_OPTOUT_KEY), '1')
  assert.equal(h1.tracker.getPrivacyState().optedOut, true)
  assert.equal(h1.tracker.getPrivacyState().trackingActive, false)

  const h2 = createHarness({
    initialOptOut: true,
    fetchImpl: async () => ({ ok: false, status: 503 }),
  })
  const inResult = await h2.tracker.optIn()
  assert.deepEqual(inResult, { ok: false, localOptOut: true })
  assert.equal(h2.local.getItem(LOCAL_OPTOUT_KEY), '1')
  assert.equal(h2.tracker.getPrivacyState().optedOut, true)
  assert.equal(h2.tracker.getPrivacyState().trackingActive, false)
})

test('DNT/GPC 生效时恢复统计只清标记，不会覆盖浏览器隐私信号', async () => {
  const h = createHarness({ initialOptOut: true, dnt: true })
  const result = await h.tracker.optIn()
  assert.equal(result.ok, true)
  assert.equal(h.local.getItem(LOCAL_OPTOUT_KEY), null)
  assert.equal(h.tracker.getPrivacyState().optedOut, false)
  assert.equal(h.tracker.getPrivacyState().dnt, true)
  assert.equal(h.tracker.getPrivacyState().trackingActive, false)
  h.tracker.pageReady({ routeName: 'home', targetType: 'home' })
  assert.equal(h.recorded.events.length, 0)
})

// ---------------------------------------------------------------- 真实 transport 联动

test('真实 transport：pageReady 经 flush 发送；退出后不再有 collect 请求', async () => {
  const calls: Array<{ url: string; init?: RequestInit }> = []
  const fetchImpl: FetchLike = async (url, init) => {
    calls.push({ url, init })
    return { ok: true, status: 200 }
  }
  const timers = {
    setTimeout: () => 1,
    clearTimeout: () => {},
  }
  let nav: NavigationSnapshot = { path: '/', routeName: 'home', query: {} }
  let id = 0
  const tracker = createAnalyticsTracker({
    enabled: true,
    isBrowser: () => true,
    getNavigation: () => nav,
    isAuthenticated: () => false,
    getPrivacySignals: () => ({ dnt: false, gpc: false, webdriver: false }),
    getLocalStorage: () => memoryStorage(),
    getSessionStorage: () => memoryStorage(),
    getCookieHeader: () => '',
    now: () => 1_000_000,
    newId: () => uuid(++id),
    transportOptions: { fetchImpl, timers, flushThreshold: 100, flushIntervalMs: 5000 },
  })

  tracker.pageReady({ routeName: 'home', targetType: 'home' })
  await tracker.flush()
  const collectAfterView = calls.filter((call) => call.url === '/api/analytics/collect')
  assert.equal(collectAfterView.length, 1)
  const body = JSON.parse(String(collectAfterView[0]!.init?.body)) as { events: AnalyticsEvent[] }
  assert.equal(body.events[0]!.eventType, 'page_view')
  assert.equal(collectAfterView[0]!.init?.keepalive, true)
  assert.equal(collectAfterView[0]!.init?.credentials, 'same-origin')

  await tracker.optOut()
  const collectAfterOptOut = calls.filter((call) => call.url === '/api/analytics/collect').length
  nav = { path: '/', routeName: 'home', query: {} }
  tracker.pageReady({ routeName: 'home', targetType: 'home' })
  tracker.trackPostClick({ postId: uuid(2001) })
  await tracker.flush()
  assert.equal(calls.filter((call) => call.url === '/api/analytics/collect').length, collectAfterOptOut)
  assert.equal(calls.at(-1)?.url, '/api/analytics/optout')
})
