/**
 * page_view 去重：同一标签页 30 秒内同一路径只记一次。
 *
 * 记录放在 sessionStorage（按标签页隔离、同一标签页刷新仍保留），因此“刷新/
 * SPA 前进后退/重复渲染”不会在 30 秒内重复计数；记录里只有路径与时间戳，不含身份信息。
 */

import type { StorageLike } from './privacy.ts'

export const PAGE_VIEW_DEDUPE_MS = 30_000
export const PAGE_VIEW_HISTORY_KEY = 'blog-analytics-pageviews'

/** path -> 最近一次成功生成 page_view 的时间（毫秒时间戳） */
export type PageViewHistory = Record<string, number>

export function shouldEmitPageView(
  history: PageViewHistory,
  path: string,
  now: number,
  windowMs = PAGE_VIEW_DEDUPE_MS,
): boolean {
  const lastAt = history[path]
  if (typeof lastAt !== 'number' || !Number.isFinite(lastAt)) return true
  return now - lastAt >= windowMs
}

/** 记录本次 page_view 并清理窗口外的旧条目（沿用的历史只在 30 秒窗口内有效） */
export function recordPageView(
  history: PageViewHistory,
  path: string,
  now: number,
  windowMs = PAGE_VIEW_DEDUPE_MS,
): PageViewHistory {
  const next: PageViewHistory = {}
  for (const [key, at] of Object.entries(history)) {
    if (typeof at !== 'number' || !Number.isFinite(at)) continue
    if (now - at < windowMs) next[key] = at
  }
  next[path] = now
  return next
}

export function readPageViewHistory(storage: StorageLike | null | undefined): PageViewHistory {
  if (!storage) return {}
  try {
    const raw = storage.getItem(PAGE_VIEW_HISTORY_KEY)
    if (!raw) return {}
    const parsed: unknown = JSON.parse(raw)
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return {}
    const history: PageViewHistory = {}
    for (const [key, value] of Object.entries(parsed as Record<string, unknown>)) {
      if (typeof value === 'number' && Number.isFinite(value)) history[key] = value
    }
    return history
  } catch {
    return {}
  }
}

export function writePageViewHistory(
  history: PageViewHistory,
  storage: StorageLike | null | undefined,
): void {
  if (!storage) return
  try {
    storage.setItem(PAGE_VIEW_HISTORY_KEY, JSON.stringify(history))
  } catch {
    /* 存储不可用（隐私模式/配额）时退化为仅内存去重，不影响页面 */
  }
}
