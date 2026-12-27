/**
 * 浏览器生命周期接线：路由离开、页面隐藏/卸载、滚动深度、全局点击委托。
 *
 * 只在真实浏览器调用；SSR/预渲染环境直接返回 null，不注册任何监听、不发送事件。
 * `main.ts` 必须在 `app.use(router)` 启动初始导航之前调用 `installAnalytics`。
 */

import type { RouteLocationNormalized, Router } from 'vue-router'
import { createAnalyticsTracker, setActiveAnalyticsTracker } from './tracker.ts'
import type { AnalyticsTracker } from './tracker.ts'
import { extractOutboundHost } from './sanitize.ts'
import { isUuid } from './ids.ts'
import { isBrowserEnvironment } from './privacy.ts'

export interface InstallAnalyticsOptions {
  /** 构建期开关：VITE_ANALYTICS_ENABLED（默认仅生产开启），由入口解析后传入 */
  enabled: boolean
  /** 来自 auth store 的登录态读取（管理员/作者登录后不采集） */
  isAuthenticated: () => boolean
}

/** 路由身份（忽略 hash；query 变化视为新页面加载，交由视图数据就绪后重新上报） */
function routeKey(route: Pick<RouteLocationNormalized, 'fullPath'>): string {
  const [withoutHash] = route.fullPath.split('#')
  return withoutHash || '/'
}

function queryRecord(query: RouteLocationNormalized['query']): Record<string, string> {
  const result: Record<string, string> = {}
  for (const [key, value] of Object.entries(query)) {
    if (Array.isArray(value)) result[key] = value[0] ?? ''
    else if (value === null || value === undefined) result[key] = ''
    else result[key] = String(value)
  }
  return result
}

function parsePosition(value: string | undefined): number | undefined {
  if (!value) return undefined
  const num = Number(value)
  return Number.isFinite(num) && num >= 1 ? num : undefined
}

export function installAnalytics(
  router: Router,
  options: InstallAnalyticsOptions,
): AnalyticsTracker | null {
  // SSR/预渲染阶段不初始化 SDK：不碰 window/document，也不挂任何监听
  if (!isBrowserEnvironment()) return null

  const tracker = createAnalyticsTracker({
    enabled: options.enabled,
    isAuthenticated: options.isAuthenticated,
    getNavigation: () => {
      const current = router.currentRoute.value
      return {
        path: current.path,
        routeName: typeof current.name === 'string' ? current.name : 'unknown',
        query: queryRecord(current.query),
      }
    },
    getReferrer: () => document.referrer,
    getLocationHref: () => window.location.href,
    getLocationSearch: () => window.location.search,
    getVisibility: () => (document.visibilityState === 'hidden' ? 'hidden' : 'visible'),
    getScroll: () => ({
      y: window.scrollY,
      scrollHeight: document.documentElement.scrollHeight,
      viewportHeight: window.innerHeight,
    }),
  })
  setActiveAnalyticsTracker(tracker)

  // 路由实际切换后结束上一个公开页面的浏览（hash 变化不算离开）
  router.afterEach((to, from, failure) => {
    if (failure) return
    if (routeKey(to) === routeKey(from)) return
    // afterEach 在 scrollBehavior 重置滚动之前触发：先抓取上一页的最终滚动深度
    tracker.handleScroll()
    tracker.handleRouteChange()
  })

  window.addEventListener('pagehide', () => {
    tracker.handleScroll()
    tracker.handlePageHide()
  })
  window.addEventListener('pageshow', (event) => {
    // bfcache 恢复：pagehide 时已发 page_leave；这里重置状态并尝试重新开 view
    if (event.persisted) tracker.handlePageShowPersisted()
  })

  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState === 'hidden') {
      tracker.handleScroll()
      tracker.handleVisibilityHidden()
    } else {
      tracker.handleVisibilityVisible()
    }
  })

  // 滚动深度：passive + rAF 节流，只更新当前 view 的最大百分比
  let scrollFrame: number | null = null
  const onScroll = () => {
    if (scrollFrame !== null) return
    if (typeof window.requestAnimationFrame === 'function') {
      scrollFrame = window.requestAnimationFrame(() => {
        scrollFrame = null
        tracker.handleScroll()
      })
    } else {
      scrollFrame = window.setTimeout(() => {
        scrollFrame = null
        tracker.handleScroll()
      }, 100)
    }
  }
  window.addEventListener('scroll', onScroll, { passive: true })

  /**
   * 全局点击委托（捕获阶段，不干扰路由/主题自身的点击处理）：
   *   - 站内文章链接（带 data-post-id，或回退识别 /post/<uuid>）→ post_click /
   *     URL 搜索页命中上下文时 → search_result_click（由 tracker 判定）；
   *   - 站外 http(s) 链接 → outbound_click（只取域名）；
   *   - mailto:/tel:/锚点/站内非文章链接忽略。
   */
  const onClick = (event: MouseEvent) => {
    const target = event.target
    if (!(target instanceof Element)) return
    const anchor = target.closest('a[href]')
    if (!(anchor instanceof HTMLAnchorElement)) return
    const href = anchor.getAttribute('href')
    if (!href || href.trim().startsWith('#')) return

    const currentHref = window.location.href
    let url: URL
    let currentUrl: URL
    try {
      url = new URL(href, currentHref)
      currentUrl = new URL(currentHref)
    } catch {
      return
    }
    if (url.protocol !== 'http:' && url.protocol !== 'https:') return

    if (url.hostname.toLowerCase() === currentUrl.hostname.toLowerCase()) {
      const postId = anchor.dataset.postId ?? ''
      if (isUuid(postId)) {
        tracker.trackPostClick({
          postId,
          targetSlug: anchor.dataset.postSlug ?? null,
          position: parsePosition(anchor.dataset.postPosition),
        })
        return
      }
      // 未带 data-post-id 的旧链接：仅当路径是 /post/<uuid> 且不是当前页时兜底
      if (url.pathname === currentUrl.pathname) return
      const match = /^\/post\/([^/]+)\/?$/.exec(url.pathname)
      if (!match) return
      const param = decodeURIComponent(match[1] ?? '')
      if (isUuid(param)) {
        tracker.trackPostClick({ postId: param, targetSlug: anchor.dataset.postSlug ?? null })
      }
      return
    }

    const host = extractOutboundHost(href, currentHref)
    if (host) tracker.trackOutboundClick({ targetHost: host })
  }
  document.addEventListener('click', onClick, true)

  return tracker
}
