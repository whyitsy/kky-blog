/**
 * 后台数据看板的纯函数工具（无 DOM / 无 Vue 依赖，便于 node --test 覆盖）。
 *
 * 原则：空值、样本不足、上期无数据都不伪装成 0 / 0% / 假增长。
 */

export type RangePreset = '7' | '30' | '90' | '365' | 'custom'

export const RANGE_PRESETS: readonly { value: Exclude<RangePreset, 'custom'>; label: string; days: number }[] = [
  { value: '7', label: '7 天', days: 7 },
  { value: '30', label: '30 天', days: 30 },
  { value: '90', label: '90 天', days: 90 },
  { value: '365', label: '365 天', days: 365 },
]

/** 下方样本阈值：低于该值不显示比率（只显示绝对数） */
export const RATE_SAMPLE_THRESHOLD = 30

export function pad2(n: number): string {
  return n < 10 ? `0${n}` : String(n)
}

/** Date → 本地自然日 yyyy-MM-dd（input[type=date] 的格式） */
export function formatDateInput(date: Date): string {
  return `${date.getFullYear()}-${pad2(date.getMonth() + 1)}-${pad2(date.getDate())}`
}

/** 解析 yyyy-MM-dd（本地自然日）；非法返回 null */
export function parseDateInput(value: string): Date | null {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) return null
  const [y, m, d] = value.split('-').map(Number)
  const date = new Date(y, m - 1, d)
  if (date.getFullYear() !== y || date.getMonth() !== m - 1 || date.getDate() !== d) return null
  return date
}

export function addDays(date: Date, days: number): Date {
  const copy = new Date(date.getFullYear(), date.getMonth(), date.getDate())
  copy.setDate(copy.getDate() + days)
  return copy
}

/** 预设区间：含今天在内的最近 N 天（from = today - (days-1)，to = today） */
export function resolvePresetRange(days: number, today: Date = new Date()): { from: string; to: string } {
  const to = new Date(today.getFullYear(), today.getMonth(), today.getDate())
  const from = addDays(to, -(Math.max(1, days) - 1))
  return { from: formatDateInput(from), to: formatDateInput(to) }
}

/** 区间天数（含首尾）；任一侧非法返回 null */
export function rangeDayCount(from: string, to: string): number | null {
  const f = parseDateInput(from)
  const t = parseDateInput(to)
  if (!f || !t) return null
  return Math.floor((t.getTime() - f.getTime()) / 86_400_000) + 1
}

/** 前端基础校验（最终规则以后端为准：from ≤ to，≤365 天） */
export function validateRange(from: string, to: string): string {
  const f = parseDateInput(from)
  const t = parseDateInput(to)
  if (!f || !t) return '请选择合法的日期（yyyy-MM-dd）'
  if (f.getTime() > t.getTime()) return '开始日期不能晚于结束日期'
  const days = rangeDayCount(from, to) ?? 0
  if (days > 365) return '日期范围不能超过 365 天'
  return ''
}

/** 根据 from/to 反推是否恰好匹配某个预设；不匹配返回 custom */
export function detectPreset(from: string, to: string, today: Date = new Date()): RangePreset {
  for (const preset of RANGE_PRESETS) {
    const range = resolvePresetRange(preset.days, today)
    if (range.from === from && range.to === to) return preset.value
  }
  return 'custom'
}

/** 千分位整数/小数（计数不显示小数；KPI 用完整数字） */
export function formatNumber(value: number | null | undefined, digits = 0): string {
  if (value === null || value === undefined || !Number.isFinite(value)) return '—'
  return value.toLocaleString('zh-CN', {
    minimumFractionDigits: digits,
    maximumFractionDigits: digits,
  })
}

/** 坐标轴/紧凑数字：1.2 万 / 3.4 亿 */
export function formatCompact(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) return '—'
  const abs = Math.abs(value)
  if (abs >= 100_000_000) return `${trimZero((value / 100_000_000).toFixed(1))} 亿`
  if (abs >= 10_000) return `${trimZero((value / 10_000).toFixed(1))} 万`
  return formatNumber(value)
}

function trimZero(text: string): string {
  return text.replace(/\.0$/, '')
}

/**
 * 比率（后端返回 0..1 小数）→ 百分比文本。
 * null / 非有限值 → "—"；样本不足时调用方另行决定是否传 null。
 */
export function formatPercent(value: number | null | undefined, digits = 1): string {
  if (value === null || value === undefined || !Number.isFinite(value)) return '—'
  return `${(value * 100).toFixed(digits)}%`
}

/** 环比：+12.3% / -5.0% / — */
export function formatDeltaPercent(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) return '—'
  const sign = value > 0 ? '+' : ''
  return `${sign}${value.toFixed(1)}%`
}

export type DeltaDirection = 'up' | 'down' | 'flat' | 'none'

export function deltaDirection(value: number | null | undefined): DeltaDirection {
  if (value === null || value === undefined || !Number.isFinite(value)) return 'none'
  if (value > 0) return 'up'
  if (value < 0) return 'down'
  return 'flat'
}

/** 样本是否足够展示比率类指标 */
export function sampleSufficient(sample: number | null | undefined, threshold = RATE_SAMPLE_THRESHOLD): boolean {
  return typeof sample === 'number' && Number.isFinite(sample) && sample >= threshold
}

/**
 * 比率展示：先看后端是否给出值（分母为 0 时为 null），再看样本阈值。
 * 返回 null 表示应显示“样本不足/—”，避免伪造 0%。
 */
export function displayRate(
  value: number | null | undefined,
  sample: number | null | undefined,
  threshold = RATE_SAMPLE_THRESHOLD,
): string | null {
  if (value === null || value === undefined || !Number.isFinite(value)) return null
  if (!sampleSufficient(sample, threshold)) return null
  return formatPercent(value)
}

/** 来源类型中文标签 */
export const SOURCE_TYPE_LABELS: Record<string, string> = {
  direct: '直接访问',
  internal: '站内跳转',
  search: '搜索引擎',
  social: '社交平台',
  referral: '外部链接',
  campaign: '活动（UTM）',
}

export function sourceTypeLabel(key: string | null | undefined): string {
  if (!key) return '未知'
  return SOURCE_TYPE_LABELS[key] ?? key
}

export const DEVICE_LABELS: Record<string, string> = {
  desktop: '桌面端',
  mobile: '移动端',
  tablet: '平板',
  bot: '机器人',
  other: '其他',
}

export const BROWSER_LABELS: Record<string, string> = {
  chrome: 'Chrome',
  edge: 'Edge',
  firefox: 'Firefox',
  safari: 'Safari',
  opera: 'Opera',
  ie: 'IE',
  curl: 'curl',
  wget: 'wget',
  other: '其他',
}

export const OS_LABELS: Record<string, string> = {
  windows: 'Windows',
  macos: 'macOS',
  ios: 'iOS',
  android: 'Android',
  linux: 'Linux',
  other: '其他',
}

export function breakdownLabel(kind: 'device' | 'browser' | 'os' | 'raw', key: string | null | undefined): string {
  if (!key) return '未知'
  if (kind === 'device') return DEVICE_LABELS[key] ?? key
  if (kind === 'browser') return BROWSER_LABELS[key] ?? key
  if (kind === 'os') return OS_LABELS[key] ?? key
  return key
}

/**
 * Top N + 其他：把排序后的条目截断，其余合并为「其他」。
 * 合并后值为 0 的「其他」不保留；输入值 <=0 的计数项也会保留（由调用方决定是否过滤）。
 */
export function topNAndOther<T extends { name: string; value: number }>(
  items: T[],
  n: number,
): { name: string; value: number }[] {
  if (n <= 0) return items.length ? [{ name: '其他', value: sum(items.map((i) => i.value)) }] : []
  if (items.length <= n) return items.map((i) => ({ name: i.name, value: i.value }))
  const head = items.slice(0, n).map((i) => ({ name: i.name, value: i.value }))
  const rest = sum(items.slice(n).map((i) => i.value))
  if (rest > 0) head.push({ name: '其他', value: rest })
  return head
}

function sum(values: number[]): number {
  return values.reduce((acc, v) => acc + (Number.isFinite(v) ? v : 0), 0)
}

/** 截断长标签（轴标签/图例用，完整文本留给 tooltip） */
export function truncateLabel(text: string, max = 12): string {
  if (text.length <= max) return text
  return `${text.slice(0, max)}…`
}

/**
 * 按站点时区格式化 ISO 时间：yyyy-MM-dd HH:mm。
 * 使用 Intl 的 timeZone，避免把站点时区数据按浏览器本地时区误读。
 */
export function formatDateTimeInZone(iso: string | null | undefined, timeZone: string): string {
  if (!iso) return '—'
  const date = new Date(iso)
  if (Number.isNaN(date.getTime())) return '—'
  try {
    const parts = new Intl.DateTimeFormat('zh-CN', {
      timeZone,
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
      hour12: false,
    }).formatToParts(date)
    const get = (type: string) => parts.find((p) => p.type === type)?.value ?? ''
    return `${get('year')}-${get('month')}-${get('day')} ${get('hour')}:${get('minute')}`
  } catch {
    return `${date.getFullYear()}-${pad2(date.getMonth() + 1)}-${pad2(date.getDate())} ${pad2(date.getHours())}:${pad2(date.getMinutes())}`
  }
}

/** 按站点时区只取日期：yyyy-MM-dd */
export function formatDateInZone(iso: string | null | undefined, timeZone: string): string {
  const full = formatDateTimeInZone(iso, timeZone)
  return full === '—' ? full : full.slice(0, 10)
}

/** 时长（毫秒）→ 人类可读：1.2 秒 / 2 分 3 秒 */
export function formatDurationMs(ms: number | null | undefined): string {
  if (ms === null || ms === undefined || !Number.isFinite(ms) || ms < 0) return '—'
  if (ms < 1000) return `${Math.round(ms)} ms`
  const totalSeconds = ms / 1000
  if (totalSeconds < 60) return `${totalSeconds.toFixed(1)} 秒`
  const minutes = Math.floor(totalSeconds / 60)
  const seconds = Math.round(totalSeconds - minutes * 60)
  if (minutes < 60) return seconds > 0 ? `${minutes} 分 ${seconds} 秒` : `${minutes} 分`
  const hours = Math.floor(minutes / 60)
  const restMinutes = minutes % 60
  return `${hours} 小时 ${restMinutes} 分`
}

/** IP 脱敏（最近访问表格用；完整 IP 仅在 AdminOnly 安全页保留） */
export function maskIp(ip: string | null | undefined): string {
  if (!ip) return '—'
  const value = ip.trim()
  if (value.includes(':')) {
    // IPv6：只保留前两段
    const parts = value.split(':').filter((p) => p.length > 0)
    return parts.length <= 2 ? '****' : `${parts[0]}:${parts[1]}:***`
  }
  const parts = value.split('.')
  if (parts.length !== 4) return '***'
  return `${parts[0]}.${parts[1]}.*.*`
}

/** 最近访问路径截断展示（完整路径留在 title） */
export function truncatePath(path: string | null | undefined, max = 32): string {
  if (!path) return '—'
  if (path.length <= max) return path
  return `${path.slice(0, max - 1)}…`
}

/** 统一空/失败文案（不能把网络异常说成没有数据） */
export function errorMessageOf(e: unknown, fallback = '加载失败，请稍后重试'): string {
  return e instanceof Error && e.message ? e.message : fallback
}
