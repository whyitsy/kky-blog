/**
 * 埋点字段清洗（纯函数，可被 node --test 直接覆盖）。
 *
 * 原则：
 *   - 只发送必要字段，长度/控制字符按后端列定义截断；
 *   - referrer 只保留协议+主机+路径，去掉 query/fragment/userinfo；
 *   - UTM 只取 utm_* 五个字段；
 *   - 外链只保留目标域名（hostname），不保存完整 URL/query；
 *   - 站内路径去掉 query/hash，并清除 `..` 段，避免把异常路径发给后端。
 */

import type { UtmParams } from './types.ts'

const CONTROL_CHARS = /[\u0000-\u001F\u007F]+/g

/** 按 Unicode 码点截断，避免把 emoji 等代理对切成半个字符 */
export function truncateCodePoints(value: string, max: number): string {
  if (max <= 0) return ''
  const chars = Array.from(value)
  return chars.length <= max ? value : chars.slice(0, max).join('')
}

/** 通用文本清洗：控制字符替换为空格、去首尾空白、按码点截断 */
export function sanitizeText(value: unknown, max: number): string {
  if (value === null || value === undefined) return ''
  const raw = typeof value === 'string' ? value : String(value)
  return truncateCodePoints(raw.replace(CONTROL_CHARS, ' ').trim(), max)
}

/** 搜索词：去首尾空白、过滤控制字符、最长 100 字符 */
export function sanitizeSearchQuery(value: unknown): string {
  // 控制字符（含换行）先被替换为空格，再合并连续空白，避免搜索词里出现多空格噪声
  return truncateCodePoints(sanitizeText(value, 100).replace(/\s+/g, ' '), 100)
}

/** 页面路径：不含 query/hash，以 `/` 开头，去掉 `.`/`..` 与多余斜杠，最长 500 */
export function sanitizePath(value: unknown): string {
  let path = typeof value === 'string' ? value : ''
  const queryIndex = path.indexOf('?')
  if (queryIndex >= 0) path = path.slice(0, queryIndex)
  const hashIndex = path.indexOf('#')
  if (hashIndex >= 0) path = path.slice(0, hashIndex)
  path = path.replace(CONTROL_CHARS, '').trim()
  const segments = path.split('/').filter((segment) => segment !== '' && segment !== '.' && segment !== '..')
  const normalized = `/${segments.join('/')}`
  return truncateCodePoints(normalized || '/', 500)
}

/** 路由名（用于统计分组），最长 50 */
export function sanitizeRouteName(value: unknown): string {
  return sanitizeText(value, 50) || 'unknown'
}

/** slug 快照，最长 200 */
export function sanitizeTargetSlug(value: unknown): string {
  return sanitizeText(value, 200)
}

/** 域名：小写、去尾点、最长 255 */
export function sanitizeHost(value: unknown): string {
  return sanitizeText(value, 255).toLowerCase().replace(/\.$/, '')
}

/** UTM 对象清洗：只保留五个内置字段，空值不发送 */
export function sanitizeUtm(input: UtmParams | null | undefined): UtmParams | undefined {
  if (!input) return undefined
  const out: UtmParams = {}
  const keys: Array<keyof UtmParams> = ['source', 'medium', 'campaign', 'term', 'content']
  for (const key of keys) {
    const value = sanitizeText(input[key], 100)
    if (value) out[key] = value
  }
  return Object.keys(out).length > 0 ? out : undefined
}

const UTM_QUERY_KEYS: Record<string, keyof UtmParams> = {
  utm_source: 'source',
  utm_medium: 'medium',
  utm_campaign: 'campaign',
  utm_term: 'term',
  utm_content: 'content',
}

/** 从 location.search（可带或不带 `?`）读取 UTM；没有任何有效值时返回 undefined */
export function parseUtm(search: unknown): UtmParams | undefined {
  if (typeof search !== 'string' || !search) return undefined
  let params: URLSearchParams
  try {
    params = new URLSearchParams(search.startsWith('?') ? search.slice(1) : search)
  } catch {
    return undefined
  }
  const input: UtmParams = {}
  for (const [queryKey, field] of Object.entries(UTM_QUERY_KEYS)) {
    const value = params.get(queryKey)
    if (value !== null) input[field] = value
  }
  return sanitizeUtm(input)
}

/** 脱敏 referrer：只保留 `协议://主机/路径`，去掉 query/fragment/userinfo，最长 1000 */
export function sanitizeReferrerUrl(value: unknown): string | undefined {
  if (typeof value !== 'string' || !value.trim()) return undefined
  try {
    const url = new URL(value.trim())
    if (url.protocol !== 'http:' && url.protocol !== 'https:') return undefined
    return truncateCodePoints(`${url.origin}${url.pathname}`, 1000)
  } catch {
    return undefined
  }
}

/**
 * 判断 referrer 是否来自外站。
 * 以 hostname 比较（本站 http→https 或端口差异仍视为站内）；无法解析当前地址时保守返回 false。
 */
export function isExternalReferrer(referrer: unknown, currentHref: unknown): boolean {
  const safeReferrer = sanitizeReferrerUrl(referrer)
  if (!safeReferrer || typeof currentHref !== 'string' || !currentHref) return false
  try {
    const refUrl = new URL(safeReferrer)
    const currentUrl = new URL(currentHref)
    return refUrl.hostname.toLowerCase() !== currentUrl.hostname.toLowerCase()
  } catch {
    return false
  }
}

/** 外站 referrer 脱敏结果；站内/空/非法时返回 undefined（站内不传） */
export function resolveExternalReferrer(referrer: unknown, currentHref: unknown): string | undefined {
  if (!isExternalReferrer(referrer, currentHref)) return undefined
  return sanitizeReferrerUrl(referrer)
}

/**
 * 外链点击：从 href 解析目标域名。仅 http(s)、且与当前页不同 hostname 时返回域名，
 * 否则（站内、mailto/tel/javascript、锚点、非法 URL）返回 undefined。
 */
export function extractOutboundHost(href: unknown, currentHref: unknown): string | undefined {
  if (typeof href !== 'string' || !href.trim()) return undefined
  const base = typeof currentHref === 'string' && currentHref ? currentHref : undefined
  let url: URL
  try {
    url = new URL(href.trim(), base)
  } catch {
    return undefined
  }
  if (url.protocol !== 'http:' && url.protocol !== 'https:') return undefined
  if (base) {
    try {
      const current = new URL(base)
      if (url.hostname.toLowerCase() === current.hostname.toLowerCase()) return undefined
    } catch {
      /* 当前地址非法时继续按外链处理 */
    }
  }
  const host = sanitizeHost(url.hostname)
  return host || undefined
}

/** 搜索结果位次：正整数，否则 undefined */
export function normalizePosition(value: unknown): number | undefined {
  const num = typeof value === 'number' ? value : Number(value)
  if (!Number.isFinite(num) || num < 1) return undefined
  return Math.floor(num)
}

/** 结果数量：非负整数；异常值按 0 处理 */
export function normalizeResultCount(value: unknown): number {
  const num = typeof value === 'number' ? value : Number(value)
  if (!Number.isFinite(num) || num < 0) return 0
  return Math.floor(num)
}
