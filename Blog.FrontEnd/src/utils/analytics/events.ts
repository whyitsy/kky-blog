/**
 * 事件构造工厂（纯逻辑，可注入时间与 ID 生成器）。
 *
 * 只输出契约中的客户端字段；可选字段未知时省略，不发送 null 占位。
 * 事件 ID / 浏览 ID / 搜索 ID 的生成由调用方（tracker）负责；目标 ID 会校验 UUID，
 * 来自 URL query 的非法值不会进入事件（避免后端校验整条失败）。
 */

import type {
  AnalyticsEventCommon,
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
import { createUuid, normalizeUuid } from './ids.ts'
import { clampScrollPercent } from './metrics.ts'
import {
  normalizePosition,
  normalizeResultCount,
  sanitizeHost,
  sanitizePath,
  sanitizeReferrerUrl,
  sanitizeRouteName,
  sanitizeSearchQuery,
  sanitizeTargetSlug,
  sanitizeText,
  sanitizeUtm,
} from './sanitize.ts'

export interface EventDeps {
  now?: () => number
  newId?: () => string
}

export interface EventCommonInput {
  routeName: string
  targetType: TargetType
  targetId?: string | null
  targetSlug?: string | null
  path: string
  viewId?: string | null
  searchId?: string | null
  referrer?: string | null
  utm?: UtmParams | null
}

export interface PageViewInput extends EventCommonInput {
  viewId: string
}

export interface PageLeaveInput extends EventCommonInput {
  viewId: string
  dwellMs: number
  maxScrollPercent: number
  reason: PageLeaveReason
}

export interface SearchSubmitInput extends EventCommonInput {
  searchId: string
  query: string
  resultCount: number
  source: SearchSource
}

export interface SearchResultClickInput extends EventCommonInput {
  searchId: string
  postId: string
  position: number
  query: string
  resultCount: number
}

export interface PostClickInput extends EventCommonInput {
  postId: string
  from: PostClickSource
  position?: number | null
}

export interface OutboundClickInput extends EventCommonInput {
  targetHost: string
  fromPath: string
}

export interface EventFactory {
  pageView(input: PageViewInput): PageViewEvent
  pageLeave(input: PageLeaveInput): PageLeaveEvent
  searchSubmit(input: SearchSubmitInput): SearchSubmitEvent
  searchResultClick(input: SearchResultClickInput): SearchResultClickEvent
  postClick(input: PostClickInput): PostClickEvent
  outboundClick(input: OutboundClickInput): OutboundClickEvent
}

function normalizeDwellMs(value: number): number {
  if (!Number.isFinite(value) || value <= 0) return 0
  return Math.round(value)
}

/** 构造公共字段（只在已知/有效时加入可选字段） */
function buildCommon(
  eventType: AnalyticsEventType,
  input: EventCommonInput,
  now: number,
  newId: () => string,
): AnalyticsEventCommon {
  const event: AnalyticsEventCommon = {
    eventId: newId(),
    eventType,
    clientAt: new Date(now).toISOString(),
    routeName: sanitizeRouteName(input.routeName),
    targetType: input.targetType,
    path: sanitizePath(input.path),
  }
  const viewId = sanitizeText(input.viewId, 64)
  if (viewId) event.viewId = viewId
  const targetId = normalizeUuid(input.targetId)
  if (targetId) event.targetId = targetId
  const targetSlug = sanitizeTargetSlug(input.targetSlug)
  if (targetSlug) event.targetSlug = targetSlug
  const searchId = sanitizeText(input.searchId, 64)
  if (searchId) event.searchId = searchId
  const referrer = sanitizeReferrerUrl(input.referrer)
  if (referrer) event.referrer = referrer
  const utm = sanitizeUtm(input.utm)
  if (utm) event.utm = utm
  return event
}

function resolveUuidField(value: unknown): string {
  return normalizeUuid(value) ?? sanitizeText(value, 64)
}

export function createEventFactory(deps: EventDeps = {}): EventFactory {
  const now = deps.now ?? (() => Date.now())
  const newId = deps.newId ?? createUuid
  return {
    pageView(input) {
      const base = buildCommon('page_view', input, now(), newId)
      return {
        ...base,
        eventType: 'page_view',
        viewId: resolveUuidField(input.viewId),
      }
    },

    pageLeave(input) {
      const base = buildCommon('page_leave', input, now(), newId)
      return {
        ...base,
        eventType: 'page_leave',
        viewId: resolveUuidField(input.viewId),
        dwellMs: normalizeDwellMs(input.dwellMs),
        maxScrollPercent: clampScrollPercent(input.maxScrollPercent),
        reason: input.reason,
      }
    },

    searchSubmit(input) {
      const base = buildCommon('search_submit', input, now(), newId)
      return {
        ...base,
        eventType: 'search_submit',
        searchId: resolveUuidField(input.searchId),
        query: sanitizeSearchQuery(input.query),
        resultCount: normalizeResultCount(input.resultCount),
        source: input.source,
      }
    },

    searchResultClick(input) {
      const postId = resolveUuidField(input.postId)
      const base = buildCommon('search_result_click', input, now(), newId)
      return {
        ...base,
        eventType: 'search_result_click',
        targetId: base.targetId ?? normalizeUuid(postId),
        searchId: resolveUuidField(input.searchId),
        postId,
        position: normalizePosition(input.position) ?? 1,
        query: sanitizeSearchQuery(input.query),
        resultCount: normalizeResultCount(input.resultCount),
      }
    },

    postClick(input) {
      const postId = resolveUuidField(input.postId)
      const base = buildCommon('post_click', input, now(), newId)
      const position = normalizePosition(input.position)
      const event: PostClickEvent = {
        ...base,
        eventType: 'post_click',
        targetId: base.targetId ?? normalizeUuid(postId),
        postId,
        from: input.from,
      }
      if (position) event.position = position
      return event
    },

    outboundClick(input) {
      const base = buildCommon('outbound_click', input, now(), newId)
      return {
        ...base,
        eventType: 'outbound_click',
        targetHost: sanitizeHost(input.targetHost),
        fromPath: sanitizePath(input.fromPath),
      }
    },
  }
}
