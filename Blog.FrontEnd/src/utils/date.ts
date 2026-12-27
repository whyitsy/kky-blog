/**
 * 站点时间格式化（SSR 与浏览器必须输出完全一致，避免 hydration mismatch）。
 *
 * 服务端容器时区（通常 UTC）与访客浏览器时区可能不同：
 *   · 直接用 `new Date(...).getFullYear()/getMonth()` 或 `toLocaleDateString()` 会按运行环境本地时区取值；
 *   · 同一篇文章在服务端渲染出 `2026-12-27`、浏览器 hydration 时算成 `2026-12-28`
 *     （跨日/跨时区）就会触发 hydration mismatch。
 *
 * 这里统一用明确的 `Asia/Shanghai` 时区格式化，所有公开页/主题的展示日期都走这里。
 * 同时提供纯计算函数（日期部件、周数、年份），供“今天”这类信息在 SSR 与客户端保持一致。
 */

export const SITE_TIME_ZONE = 'Asia/Shanghai'

const WEEKDAYS = ['星期日', '星期一', '星期二', '星期三', '星期四', '星期五', '星期六'] as const

const PARTS_FORMATTER = new Intl.DateTimeFormat('en-CA', {
  timeZone: SITE_TIME_ZONE,
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
})

export interface SiteDateParts {
  year: number
  /** 1-12 */
  month: number
  /** 1-31 */
  day: number
  /** 0 = 星期日 … 6 = 星期六 */
  weekday: number
}

function toDate(value: string | number | Date | null | undefined): Date | null {
  if (value === null || value === undefined || value === '') return null
  const date = value instanceof Date ? value : new Date(value)
  return Number.isNaN(date.getTime()) ? null : date
}

/** 把任意时间值拆成「站点时区」的年月日与星期；非法值返回 null */
export function siteDateParts(value: string | number | Date | null | undefined): SiteDateParts | null {
  const date = toDate(value)
  if (!date) return null
  const parts = PARTS_FORMATTER.formatToParts(date)
  const year = Number(parts.find((p) => p.type === 'year')?.value)
  const month = Number(parts.find((p) => p.type === 'month')?.value)
  const day = Number(parts.find((p) => p.type === 'day')?.value)
  if (!Number.isFinite(year) || !Number.isFinite(month) || !Number.isFinite(day)) return null
  // 以 UTC 构造“站点墙钟日期”，星期几与运行环境时区无关
  const weekday = new Date(Date.UTC(year, month - 1, day)).getUTCDay()
  return { year, month, day, weekday }
}

function pad2(n: number): string {
  return String(n).padStart(2, '0')
}

/** `YYYY/MM/DD`（文章卡片、详情页日期）；非法/空返回空串 */
export function formatSiteDate(value: string | number | Date | null | undefined): string {
  const parts = siteDateParts(value)
  if (!parts) return ''
  return `${parts.year}/${pad2(parts.month)}/${pad2(parts.day)}`
}

/** `MM-DD`（归档时间轴）；非法/空返回空串 */
export function formatSiteMonthDay(value: string | number | Date | null | undefined): string {
  const parts = siteDateParts(value)
  if (!parts) return ''
  return `${pad2(parts.month)}-${pad2(parts.day)}`
}

/** `YYYY.MM.DD`（墨纸主题短日期）；非法/空回退为传入的 fallback */
export function formatSiteDottedDate(
  value: string | number | Date | null | undefined,
  fallback = '',
): string {
  const parts = siteDateParts(value)
  if (!parts) return fallback
  return `${parts.year}.${pad2(parts.month)}.${pad2(parts.day)}`
}

/** `YYYY 年 M 月 D 日`（墨纸头版日期） */
export function formatSiteLongDate(value: string | number | Date | null | undefined): string {
  const parts = siteDateParts(value)
  if (!parts) return ''
  return `${parts.year} 年 ${parts.month} 月 ${parts.day} 日`
}

/** `星期X`（墨纸头版日期行） */
export function formatSiteWeekday(value: string | number | Date | null | undefined): string {
  const parts = siteDateParts(value)
  if (!parts) return ''
  return WEEKDAYS[parts.weekday] ?? ''
}

/** 站点时区下的年份；非法/空返回 null */
export function siteYearOf(value: string | number | Date | null | undefined): number | null {
  return siteDateParts(value)?.year ?? null
}

/** 站点时区下“今年第几周”（1 起始），用于墨纸主题的期号兜底 */
export function siteWeekOfYear(value: string | number | Date | null | undefined): number {
  const parts = siteDateParts(value)
  if (!parts) return 1
  const start = Date.UTC(parts.year, 0, 1)
  const current = Date.UTC(parts.year, parts.month - 1, parts.day)
  const days = Math.floor((current - start) / 86_400_000)
  return Math.floor(days / 7) + 1
}

/** 两个时间值之间相差的整周数（+1）；任一非法返回 null */
export function siteWeeksBetween(
  startValue: string | number | Date | null | undefined,
  endValue: string | number | Date | null | undefined,
): number | null {
  const start = siteDateParts(startValue)
  const end = siteDateParts(endValue)
  if (!start || !end) return null
  const startUtc = Date.UTC(start.year, start.month - 1, start.day)
  const endUtc = Date.UTC(end.year, end.month - 1, end.day)
  return Math.floor((endUtc - startUtc) / (7 * 86_400_000)) + 1
}
