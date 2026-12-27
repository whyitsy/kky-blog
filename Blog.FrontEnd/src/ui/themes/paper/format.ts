/**
 * 墨纸主题的排版辅助函数：日期、期号、序号。
 *
 * 纯展示逻辑，不依赖任何业务模块 —— 主题页面只消费 Page Model。
 * 日期统一按站点时区（Asia/Shanghai）计算，避免服务端容器（UTC）与浏览器时区不同
 * 导致 SSR 与 hydration 输出不一致。
 */
import {
  formatSiteDottedDate,
  formatSiteLongDate,
  formatSiteWeekday,
  siteWeekOfYear,
  siteWeeksBetween,
  siteYearOf,
} from '../../../utils/date.ts'

/** 两位补零：3 -> "03" */
export function pad2(n: number): string {
  return String(n).padStart(2, '0')
}

/** 列表里的紧凑日期：2026.10.28；无日期时给「未刊」 */
export function shortDate(iso: string | null): string {
  return formatSiteDottedDate(iso, '未刊')
}

/** 头版日期：2026 年 10 月 28 日 */
export function longDate(date: Date = new Date()): string {
  return formatSiteLongDate(date)
}

/** 星期几（头版日期行用） */
export function weekday(date: Date = new Date()): string {
  return formatSiteWeekday(date)
}

/** 当前是今年第几周（没有建站日期时的期号兜底） */
export function weekOfYear(date: Date = new Date()): number {
  return siteWeekOfYear(date)
}

/**
 * 期号：建站日期存在时是「建站以来的第几周」，否则用今年第几周。
 * 目的只是给头版一个报刊式的期号感，不追求真实刊期。
 */
export function issueNumber(foundingDate?: string | null, now: Date = new Date()): number {
  const weeks = siteWeeksBetween(foundingDate, now)
  if (weeks === null) return siteWeekOfYear(now)
  return weeks > 0 ? weeks : 1
}

/** 从建站日期里取年份（头版 EST. 用） */
export function foundedYear(foundingDate?: string | null): number | null {
  return siteYearOf(foundingDate)
}
