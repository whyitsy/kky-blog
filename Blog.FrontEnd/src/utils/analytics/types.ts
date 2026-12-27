/**
 * 第一方匿名埋点：事件类型与字段契约。
 *
 * 字段名与后端 `/api/analytics/collect` 严格对齐（见 docs/埋点与SEO改造方案.md §2
 * 及阶段二裁定）。这里只包含**客户端可以上报**的字段；时间、访客、IP、UA、机器人、
 * 来源归类等服务端字段一律不出现，避免前端伪造同名服务端字段。
 */

export type AnalyticsEventType =
  | 'page_view'
  | 'page_leave'
  | 'search_submit'
  | 'search_result_click'
  | 'post_click'
  | 'outbound_click'

/** 页面/事件目标类型（与后端白名单一致） */
export type TargetType =
  | 'post'
  | 'collection'
  | 'category'
  | 'tag'
  | 'home'
  | 'list'
  | 'search'
  | 'archive'
  | 'other'

/** 搜索来源：弹窗搜索 / 列表页 URL 查询 */
export type SearchSource = 'search-modal' | 'url-query'

/**
 * 离页原因。
 * 目前实际发送 route / pagehide；visibility 预留给“切换到后台即离页”的后续策略。
 */
export type PageLeaveReason = 'route' | 'pagehide' | 'visibility'

/** 列表/卡片进入文章点击来源 */
export type PostClickSource =
  | 'home'
  | 'post-list'
  | 'taxonomy'
  | 'collection'
  | 'archive'
  | 'other'

export interface UtmParams {
  source?: string
  medium?: string
  campaign?: string
  term?: string
  content?: string
}

/** 所有事件的公共字段；可选字段在“已知”时才出现，不发送空占位 */
export interface AnalyticsEventCommon {
  eventId: string
  eventType: AnalyticsEventType
  /** 客户端时间，仅用于排障；统计以服务端接收时间为准 */
  clientAt: string
  /** 一次页面浏览的随机 UUID，用于关联 page_view 与 page_leave */
  viewId?: string
  routeName: string
  targetType: TargetType
  targetId?: string
  targetSlug?: string
  /** 规范化路径，不含 query/hash */
  path: string
  /** 仅首屏且来自外站时出现；脱敏后的 URL（无 query/fragment/userinfo） */
  referrer?: string
  /** 仅首屏出现；只包含实际存在的 utm_* 字段 */
  utm?: UtmParams
  searchId?: string
}

export interface PageViewEvent extends AnalyticsEventCommon {
  eventType: 'page_view'
  viewId: string
}

export interface PageLeaveEvent extends AnalyticsEventCommon {
  eventType: 'page_leave'
  viewId: string
  dwellMs: number
  maxScrollPercent: number
  reason: PageLeaveReason
}

export interface SearchSubmitEvent extends AnalyticsEventCommon {
  eventType: 'search_submit'
  searchId: string
  query: string
  resultCount: number
  source: SearchSource
}

export interface SearchResultClickEvent extends AnalyticsEventCommon {
  eventType: 'search_result_click'
  searchId: string
  postId: string
  /** 1 起始的搜索结果位次 */
  position: number
  query: string
  resultCount: number
}

export interface PostClickEvent extends AnalyticsEventCommon {
  eventType: 'post_click'
  postId: string
  from: PostClickSource
  position?: number
}

export interface OutboundClickEvent extends AnalyticsEventCommon {
  eventType: 'outbound_click'
  /** 仅域名（hostname），不保存完整 URL / query */
  targetHost: string
  fromPath: string
}

export type AnalyticsEvent =
  | PageViewEvent
  | PageLeaveEvent
  | SearchSubmitEvent
  | SearchResultClickEvent
  | PostClickEvent
  | OutboundClickEvent

export const ANALYTICS_COLLECT_ENDPOINT = '/api/analytics/collect'
export const ANALYTICS_OPTOUT_ENDPOINT = '/api/analytics/optout'
export const ANALYTICS_OPTIN_ENDPOINT = '/api/analytics/optin'

/** 单批最多事件数（与后端约定一致） */
export const MAX_ANALYTICS_BATCH_SIZE = 20
