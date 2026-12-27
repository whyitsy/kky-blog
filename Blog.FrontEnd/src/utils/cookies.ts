/**
 * 第一方可读 Cookie 工具（主题/配色持久化用）。
 *
 * 主题 Cookie 必须是**前端可读**的（不是 HttpOnly）：浏览器端切换主题要能写入，
 * `index.html` 的内联首屏脚本也要能同步读取；SSR 服务端从请求头 Cookie 读取同一组值，
 * 从而让服务端与浏览器的首屏主题保持一致。
 *
 * 纯函数集中在这里，便于在 Node 下直接单测（不访问 document）。
 */

export const THEME_COOKIE_NAME = 'blog-ui-theme'
export const MODE_COOKIE_NAME = 'blog-ui-mode'
/** 主题 Cookie 有效期：一年（主题是无敏感信息的 UI 偏好） */
export const UI_COOKIE_MAX_AGE = 60 * 60 * 24 * 365

/** 解析 `Cookie` 请求头（或 `document.cookie` 字符串）为键值表；非法编码按原值保留 */
export function parseCookieHeader(header: string | null | undefined): Record<string, string> {
  const result: Record<string, string> = {}
  if (!header) return result
  for (const part of header.split(';')) {
    const index = part.indexOf('=')
    if (index <= 0) continue
    const name = part.slice(0, index).trim()
    if (!name) continue
    const raw = part.slice(index + 1).trim()
    let value = raw
    try {
      value = decodeURIComponent(raw)
    } catch {
      value = raw
    }
    // 同名 Cookie 取最后一个（与浏览器/服务端常见解析一致）
    result[name] = value
  }
  return result
}

/** 从 `Cookie` 请求头里读取某个键（SSR 服务端用）；不存在返回空串 */
export function readCookieFromHeader(header: string | null | undefined, name: string): string {
  return parseCookieHeader(header)[name] ?? ''
}

/** 浏览器端读取 `document.cookie`（SSR/非浏览器环境返回空串） */
export function readClientCookie(name: string): string {
  if (typeof document === 'undefined') return ''
  return readCookieFromHeader(document.cookie, name)
}

/**
 * 序列化一个 UI 偏好 Cookie。
 * 只由浏览器脚本写入（document.cookie）；属性固定为第一方可读、SameSite=Lax，HTTPS 下加 Secure。
 */
export function serializeUiCookie(name: string, value: string, secure = false): string {
  const encoded = encodeURIComponent(value)
  return `${name}=${encoded}; Path=/; Max-Age=${UI_COOKIE_MAX_AGE}; SameSite=Lax${secure ? '; Secure' : ''}`
}

/**
 * 按优先级挑选第一个合法值：candidates 在前者优先，全不合法时返回 fallback。
 * 用于 Cookie > localStorage > 构建期默认值的主题偏好解析与合法性校验。
 */
export function pickPreference(
  candidates: readonly (string | null | undefined)[],
  isValid: (value: string) => boolean,
  fallback: string,
): string {
  for (const candidate of candidates) {
    const value = (candidate ?? '').trim()
    if (value && isValid(value)) return value
  }
  return fallback
}

/** 主题/配色偏好原始值（可能非法，由主题 store 结合注册表校验） */
export interface ThemePreferenceRaw {
  cookieTheme: string
  cookieMode: string
  storageTheme: string
  storageMode: string
  envTheme: string
  envMode: string
}

export function emptyThemePreferenceRaw(): ThemePreferenceRaw {
  return {
    cookieTheme: '',
    cookieMode: '',
    storageTheme: '',
    storageMode: '',
    envTheme: '',
    envMode: '',
  }
}
