/**
 * 隐私判定与本地偏好（纯函数 + 浏览器安全读取）。
 *
 * 触发停止发送的条件（任一命中）：
 *   - 非浏览器 / SSR（`typeof window === 'undefined'` 或 `typeof document === 'undefined'`）；
 *   - 构建期开关关闭（VITE_ANALYTICS_ENABLED，默认仅生产开启）；
 *   - DNT（`navigator.doNotTrack === '1'`）或 GPC（`navigator.globalPrivacyControl`）；
 *   - `navigator.webdriver`（自动化环境）；
 *   - 管理员/作者登录态（由 auth store 注入）；
 *   - 私密路由 `/admin`、`/me`、`/login`、`/auth`；
 *   - 用户退出统计（本地 localStorage 标记 + 服务端 `blog_optout` Cookie）。
 *
 * 本模块不在模块顶层访问 window/document/localStorage，SSR 导入安全。
 */

import { sanitizePath } from './sanitize.ts'

/** 本地退出标记（localStorage，仅前端用于“不再发请求”；服务端 `blog_optout` 为兜底） */
export const LOCAL_OPTOUT_KEY = 'blog-analytics-optout'
export const OPTOUT_COOKIE_NAME = 'blog_optout'

/** 不采集的私密路径前缀 */
export const PRIVATE_ANALYTICS_PREFIXES = ['/admin', '/me', '/login', '/auth'] as const

export interface StorageLike {
  getItem(key: string): string | null
  setItem(key: string, value: string): void
  removeItem(key: string): void
}

export interface BrowserPrivacySignals {
  dnt: boolean
  gpc: boolean
  webdriver: boolean
}

/** 供测试注入的最小 navigator 形状（真实 navigator 也满足） */
export interface PrivacyNavigatorLike {
  doNotTrack?: string | null
  globalPrivacyControl?: boolean
  webdriver?: boolean
}

export interface PrivacySignals {
  enabled: boolean
  ssr: boolean
  dnt: boolean
  gpc: boolean
  webdriver: boolean
  optedOut: boolean
  authenticated: boolean
  privateRoute: boolean
}

/**
 * 解析 VITE_ANALYTICS_ENABLED：
 *   - 未设置/空串：默认仅生产启用（isProd）；
 *   - true/1/on：显式开启（本地联调）；false/0/off：关闭；
 *   - 其他未知值：回退到“仅生产启用”，避免本地误污染。
 */
export function resolveAnalyticsEnabled(raw: string | null | undefined, isProd: boolean): boolean {
  if (raw === undefined || raw === null || raw === '') return isProd
  const normalized = String(raw).trim().toLowerCase()
  if (normalized === 'true' || normalized === '1' || normalized === 'on') return true
  if (normalized === 'false' || normalized === '0' || normalized === 'off') return false
  return isProd
}

/** 是否运行在浏览器（SSR/预渲染阶段为 false，所有采集逻辑必须早退） */
export function isBrowserEnvironment(): boolean {
  return typeof window !== 'undefined' && typeof document !== 'undefined'
}

/** 私密路径判断（精确匹配或子路径；`/menu` 等相似前缀不会误伤） */
export function isPrivateAnalyticsPath(path: unknown): boolean {
  const normalized = sanitizePath(typeof path === 'string' ? path : '')
  return PRIVATE_ANALYTICS_PREFIXES.some(
    (prefix) => normalized === prefix || normalized.startsWith(`${prefix}/`),
  )
}

/** 统一的采集闸门：所有条件都为“可采集”时才返回 true */
export function isTrackingAllowed(signals: PrivacySignals): boolean {
  if (signals.ssr || !signals.enabled) return false
  if (signals.dnt || signals.gpc || signals.webdriver) return false
  if (signals.optedOut || signals.authenticated || signals.privateRoute) return false
  return true
}

/** 读取浏览器隐私信号；可注入 navigator-like 供单测 */
export function detectPrivacySignals(
  navigatorLike?: PrivacyNavigatorLike | null,
): BrowserPrivacySignals {
  const nav =
    navigatorLike === undefined
      ? typeof navigator !== 'undefined'
        ? (navigator as unknown as PrivacyNavigatorLike)
        : null
      : navigatorLike
  return {
    dnt: nav?.doNotTrack === '1',
    gpc: nav?.globalPrivacyControl === true,
    webdriver: nav?.webdriver === true,
  }
}

export function getBrowserLocalStorage(): StorageLike | null {
  try {
    return typeof window !== 'undefined' ? window.localStorage : null
  } catch {
    return null
  }
}

export function getBrowserSessionStorage(): StorageLike | null {
  try {
    return typeof window !== 'undefined' ? window.sessionStorage : null
  } catch {
    return null
  }
}

export function getBrowserCookieHeader(): string {
  try {
    return typeof document !== 'undefined' ? document.cookie : ''
  } catch {
    return ''
  }
}

function resolveStorage(
  storage: StorageLike | null | undefined,
  fallback: () => StorageLike | null,
): StorageLike | null {
  return storage === undefined ? fallback() : storage
}

/** 读取本地退出标记；storage 不可用时保守返回 false（页面仍可继续） */
export function readLocalOptOut(storage?: StorageLike | null): boolean {
  const target = resolveStorage(storage, getBrowserLocalStorage)
  if (!target) return false
  try {
    return target.getItem(LOCAL_OPTOUT_KEY) === '1'
  } catch {
    return false
  }
}

/** 写入/清除本地退出标记；storage 不可用时静默忽略（服务端 Cookie 仍兜底） */
export function writeLocalOptOut(optedOut: boolean, storage?: StorageLike | null): void {
  const target = resolveStorage(storage, getBrowserLocalStorage)
  if (!target) return
  try {
    if (optedOut) target.setItem(LOCAL_OPTOUT_KEY, '1')
    else target.removeItem(LOCAL_OPTOUT_KEY)
  } catch {
    /* 存储不可用：本次会话仍由内存状态阻止发送 */
  }
}

/**
 * 尽力读取服务端退出 Cookie（`blog_optout`）。
 *
 * 注意：若后端把该 Cookie 设为 HttpOnly（推荐），JS 读取不到它，本函数会返回 false；
 * 此时退出的“不发送”由本地标记保证、服务端拒收由 Cookie 保证，二者互补。
 * 若后端把 Cookie 设为非 HttpOnly，这里能感知到并在隐私页显示/停止发送。
 */
export function hasOptOutCookie(cookieHeader: unknown): boolean {
  if (typeof cookieHeader !== 'string' || !cookieHeader) return false
  for (const part of cookieHeader.split(';')) {
    const trimmed = part.trim()
    if (!trimmed.startsWith(`${OPTOUT_COOKIE_NAME}=`)) continue
    const value = trimmed.slice(OPTOUT_COOKIE_NAME.length + 1).trim()
    if (value && value !== '0' && value.toLowerCase() !== 'false') return true
  }
  return false
}
