import { getWithSignal } from './http'
import type {
  AnalyticsAudienceDto,
  AnalyticsOverviewDto,
  AnalyticsSearchDto,
  AnalyticsTrafficDto,
  AnalyticsVisitsDto,
  DashboardContentDto,
  DashboardOpsDto,
  DashboardSeoDto,
} from '@/types'

/** 后台数据看板查询（仅 Admin；后端统一校验区间、时区与分页） */
export interface AnalyticsRangeParams {
  from?: string
  to?: string
  signal?: AbortSignal
}

export interface AnalyticsVisitsParams extends AnalyticsRangeParams {
  page?: number
  pageSize?: number
  path?: string
  source?: string
}

export interface AnalyticsContentParams extends AnalyticsRangeParams {
  /** 陈旧内容阈值（月，1–120，默认 12） */
  staleMonths?: number
}

const base = '/api/admin/analytics'

export function getAnalyticsOverview(params: AnalyticsRangeParams = {}): Promise<AnalyticsOverviewDto> {
  return getWithSignal<AnalyticsOverviewDto>(
    `${base}/overview`,
    { from: params.from, to: params.to },
    params.signal,
  )
}

export function getAnalyticsTraffic(params: AnalyticsRangeParams = {}): Promise<AnalyticsTrafficDto> {
  return getWithSignal<AnalyticsTrafficDto>(
    `${base}/traffic`,
    { from: params.from, to: params.to },
    params.signal,
  )
}

export function getAnalyticsAudience(params: AnalyticsRangeParams = {}): Promise<AnalyticsAudienceDto> {
  return getWithSignal<AnalyticsAudienceDto>(
    `${base}/audience`,
    { from: params.from, to: params.to },
    params.signal,
  )
}

export function getAnalyticsSearch(params: AnalyticsRangeParams = {}): Promise<AnalyticsSearchDto> {
  return getWithSignal<AnalyticsSearchDto>(
    `${base}/search`,
    { from: params.from, to: params.to },
    params.signal,
  )
}

export function getAnalyticsVisits(params: AnalyticsVisitsParams = {}): Promise<AnalyticsVisitsDto> {
  return getWithSignal<AnalyticsVisitsDto>(
    `${base}/visits`,
    {
      from: params.from,
      to: params.to,
      page: params.page,
      pageSize: params.pageSize,
      path: params.path,
      source: params.source,
    },
    params.signal,
  )
}

/** 内容：现有数据对象聚合（历史累计浏览为 Posts.ViewCount 旧口径） */
export function getAnalyticsContent(params: AnalyticsContentParams = {}): Promise<DashboardContentDto> {
  return getWithSignal<DashboardContentDto>(
    `${base}/content`,
    { from: params.from, to: params.to, staleMonths: params.staleMonths },
    params.signal,
  )
}

/** 站内 SEO 状态（不含 Search Console / Bing / 百度外部数据） */
export function getAnalyticsSeo(signal?: AbortSignal): Promise<DashboardSeoDto> {
  return getWithSignal<DashboardSeoDto>(`${base}/seo`, undefined, signal)
}

/** 运维与安全：现有采集管道 + 账号概览 + Phase 3 请求指标/安全事件/SSR 路由事件/操作审计 */
export function getAnalyticsOps(params: AnalyticsRangeParams = {}): Promise<DashboardOpsDto> {
  return getWithSignal<DashboardOpsDto>(
    `${base}/ops`,
    { from: params.from, to: params.to },
    params.signal,
  )
}
