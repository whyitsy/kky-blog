/**
 * 第一方匿名埋点模块入口。
 *
 * 视图/组件从这里引用 track* 与隐私控制；入口 `main.ts` 调用 installAnalytics。
 * 所有模块在 SSR/Node 下导入安全（不在顶层访问 window/document）。
 */

export { installAnalytics } from './lifecycle.ts'
export type { InstallAnalyticsOptions } from './lifecycle.ts'

export {
  clearUrlSearchContext,
  createAnalyticsTracker,
  derivePostClickFrom,
  getActiveAnalyticsTracker,
  getAnalyticsPrivacyState,
  optInAnalytics,
  optOutAnalytics,
  setUrlSearchContext,
  trackOutboundClick,
  trackPageReady,
  trackPostClick,
  trackSearchResultClick,
  trackSearchSubmit,
} from './tracker.ts'
export type {
  AnalyticsPrivacyState,
  AnalyticsTracker,
  AnalyticsTrackerOptions,
  NavigationSnapshot,
  OptActionResult,
  PageReadyContext,
  PostClickInput,
  SearchResultClickInput,
  SearchSubmitInput,
  UrlSearchContext,
} from './tracker.ts'

export { createUuid, isUuid, normalizeUuid, uuidV4FromBytes } from './ids.ts'
export { resolveAnalyticsEnabled } from './privacy.ts'
export type {
  AnalyticsEvent,
  AnalyticsEventType,
  OutboundClickEvent,
  PageLeaveEvent,
  PageLeaveReason,
  PageViewEvent,
  PostClickEvent,
  PostClickSource,
  SearchResultClickEvent,
  SearchSource,
  SearchSubmitEvent,
  TargetType,
  UtmParams,
} from './types.ts'
