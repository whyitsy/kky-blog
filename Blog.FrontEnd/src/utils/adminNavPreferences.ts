/**
 * 后台侧栏导航偏好（仅顺序；导航设置面板与显示/隐藏开关已按用户要求移除）。
 *
 * 设计要点：
 *   - 顺序以导航项的 `to` 标识保存（而不是下标），ADMIN_NAV_ITEMS 调整后不会错位；
 *   - 每次读取、写入、修改都会先 normalize：剔除未知项、去重，并按默认顺序补齐新增项，
 *     因此任何一次拖动都不会让某个后台页面从配置里永久消失；
 *   - 持久化结构带版本号；v2 只存 order；旧 v1 的 hidden 字段升级后忽略（所有入口恢复常显），
 *     但保留 v1 中的 order，用户之前拖出来的顺序不丢；
 *   - 模块顶层不访问 window/localStorage（SSR 与 node:test 导入安全），由调用方注入 Storage。
 */
import { ADMIN_NAV_ITEMS, type AdminNavItem } from './adminNavigation.ts'

/** 仅保存当前浏览器侧栏顺序的 localStorage 键（无敏感信息） */
export const ADMIN_NAV_PREFS_STORAGE_KEY = 'blog-admin-nav-prefs'
/** 持久化结构版本；v2 = 仅顺序（v1 的 hidden 已废弃） */
export const ADMIN_NAV_PREFS_VERSION = 2
/** 兼容读取的旧版本（只取 order，忽略 hidden） */
const LEGACY_ORDERS_ONLY_VERSION = 1

/** 顺序偏好（始终包含全部已知导航项，渲染时不会遗漏任何页面） */
export interface AdminNavPrefs {
  order: string[]
}

/** 写入 localStorage 的带版本对象 */
export interface AdminNavPrefsRecord extends AdminNavPrefs {
  version: number
}

/** 最小存储接口：浏览器 localStorage 天然满足，测试可注入内存实现 */
export interface AdminNavStorage {
  getItem(key: string): string | null
  setItem(key: string, value: string): void
}

function defaultOrder(items: AdminNavItem[]): string[] {
  return items.map((item) => item.to)
}

/** 旧偏好兼容：文章管理旧路径 /admin 映射到新路径 /admin/posts（仅当新路径在导航项中） */
const LEGACY_ADMIN_NAV_ALIASES: Record<string, string> = {
  '/admin': '/admin/posts',
}

function normalizeNavTo(value: unknown, known: Set<string>): string | null {
  if (typeof value !== 'string') return null
  if (known.has(value)) return value
  const mapped = LEGACY_ADMIN_NAV_ALIASES[value]
  return mapped && known.has(mapped) ? mapped : null
}

function normalizeStringList(value: unknown, known: Set<string>): string[] | null {
  if (!Array.isArray(value)) return null
  const result: string[] = []
  const seen = new Set<string>()
  for (const entry of value) {
    const normalized = normalizeNavTo(entry, known)
    if (!normalized || seen.has(normalized)) continue
    seen.add(normalized)
    result.push(normalized)
  }
  return result
}

/**
 * 把任意来源的数据规范成合法顺序：
 *   - order 只保留已知且不重复的 `to`，再把缺失的已知项按 ADMIN_NAV_ITEMS 默认顺序补到末尾；
 * 永不抛异常，输入非法时返回默认顺序。
 */
export function normalizeAdminNavPrefs(
  raw: unknown,
  items: AdminNavItem[] = ADMIN_NAV_ITEMS,
): AdminNavPrefs {
  const known = new Set(defaultOrder(items))
  const defaults = defaultOrder(items)
  if (!raw || typeof raw !== 'object' || Array.isArray(raw)) {
    return { order: defaults }
  }

  const record = raw as { order?: unknown }
  const storedOrder = normalizeStringList(record.order, known)
  if (!storedOrder) return { order: defaults }

  const order = [...storedOrder]
  for (const to of defaults) {
    if (!order.includes(to)) order.push(to)
  }
  return { order }
}

/** 默认偏好：默认顺序 */
export function resetAdminNavPrefs(items: AdminNavItem[] = ADMIN_NAV_ITEMS): AdminNavPrefs {
  return normalizeAdminNavPrefs(null, items)
}

/**
 * 解析 localStorage 原始字符串；非法 JSON / 非对象 / 不支持的版本都回退默认。
 * 兼容 v1（含 hidden 的旧对象）与无 version 的早期对象：只读取 order，hidden 一律忽略。
 */
export function parseAdminNavPrefs(
  raw: string | null | undefined,
  items: AdminNavItem[] = ADMIN_NAV_ITEMS,
): AdminNavPrefs {
  if (!raw) return normalizeAdminNavPrefs(null, items)
  let parsed: unknown
  try {
    parsed = JSON.parse(raw)
  } catch {
    return normalizeAdminNavPrefs(null, items)
  }
  if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
    return normalizeAdminNavPrefs(null, items)
  }
  const version = (parsed as { version?: unknown }).version
  if (
    version !== undefined &&
    version !== LEGACY_ORDERS_ONLY_VERSION &&
    version !== ADMIN_NAV_PREFS_VERSION
  ) {
    return normalizeAdminNavPrefs(null, items)
  }
  return normalizeAdminNavPrefs(parsed, items)
}

/** 序列化为带版本的 JSON（v2 只写 order）；写入前先规范化，避免把脏数据落盘 */
export function serializeAdminNavPrefs(
  prefs: AdminNavPrefs,
  items: AdminNavItem[] = ADMIN_NAV_ITEMS,
): string {
  const normalized = normalizeAdminNavPrefs(prefs, items)
  const record: AdminNavPrefsRecord = {
    version: ADMIN_NAV_PREFS_VERSION,
    order: normalized.order,
  }
  return JSON.stringify(record)
}

/**
 * 从存储读取顺序。storage 为空（SSR/隐私模式）或读取抛错时返回默认；
 * 存储里是坏数据时 parse 也会回退默认。
 */
export function loadAdminNavPrefs(
  storage: AdminNavStorage | null | undefined,
  items: AdminNavItem[] = ADMIN_NAV_ITEMS,
): AdminNavPrefs {
  if (!storage) return normalizeAdminNavPrefs(null, items)
  try {
    return parseAdminNavPrefs(storage.getItem(ADMIN_NAV_PREFS_STORAGE_KEY), items)
  } catch {
    return normalizeAdminNavPrefs(null, items)
  }
}

/**
 * 保存顺序（先规范化再写）。写入失败（配额满/隐私模式禁写）不抛错，
 * 返回规范化后的偏好，调用方仍可让本次会话生效。
 */
export function saveAdminNavPrefs(
  storage: AdminNavStorage | null | undefined,
  prefs: AdminNavPrefs,
  items: AdminNavItem[] = ADMIN_NAV_ITEMS,
): AdminNavPrefs {
  const normalized = normalizeAdminNavPrefs(prefs, items)
  if (storage) {
    try {
      storage.setItem(ADMIN_NAV_PREFS_STORAGE_KEY, serializeAdminNavPrefs(normalized, items))
    } catch {
      /* 写入失败不影响本次会话内的顺序 */
    }
  }
  return normalized
}

/**
 * 拖拽/键盘重排：把 fromTo 移动到 targetTo 的 before/after 位置。
 * 未知项、目标为自身等情况安全返回规范化后的原偏好。
 */
export function reorderAdminNav(
  prefs: AdminNavPrefs,
  fromTo: string,
  targetTo: string,
  position: 'before' | 'after' = 'before',
  items: AdminNavItem[] = ADMIN_NAV_ITEMS,
): AdminNavPrefs {
  const normalized = normalizeAdminNavPrefs(prefs, items)
  if (fromTo === targetTo) return normalized
  if (!normalized.order.includes(fromTo) || !normalized.order.includes(targetTo)) {
    return normalized
  }

  const order = normalized.order.filter((to) => to !== fromTo)
  const targetIndex = order.indexOf(targetTo)
  const insertAt = position === 'after' ? targetIndex + 1 : targetIndex
  order.splice(insertAt, 0, fromTo)
  return normalizeAdminNavPrefs({ order }, items)
}

/**
 * 上移/下移一步（拖拽手柄上的 ↑/↓ 键盘操作）。边界与未知项安全 no-op。
 */
export function moveAdminNavItem(
  prefs: AdminNavPrefs,
  to: string,
  delta: number,
  items: AdminNavItem[] = ADMIN_NAV_ITEMS,
): AdminNavPrefs {
  const normalized = normalizeAdminNavPrefs(prefs, items)
  const index = normalized.order.indexOf(to)
  if (index < 0) return normalized
  const step = Math.trunc(delta)
  if (!Number.isFinite(step) || step === 0) return normalized
  const targetIndex = Math.min(Math.max(index + step, 0), normalized.order.length - 1)
  if (targetIndex === index) return normalized

  const order = [...normalized.order]
  const [moved] = order.splice(index, 1)
  if (moved === undefined) return normalized
  order.splice(targetIndex, 0, moved)
  return normalizeAdminNavPrefs({ order }, items)
}

/** 按偏好顺序返回全部导航项（始终包含全部已知项），供侧栏渲染 */
export function orderedAdminNavItems(
  prefs: AdminNavPrefs,
  items: AdminNavItem[] = ADMIN_NAV_ITEMS,
): AdminNavItem[] {
  const byTo = new Map(items.map((item) => [item.to, item]))
  const result: AdminNavItem[] = []
  for (const to of normalizeAdminNavPrefs(prefs, items).order) {
    const item = byTo.get(to)
    if (item) result.push(item)
  }
  return result
}

/**
 * 进入后台 `/admin` 时默认打开的功能页：当前侧栏顺序（localStorage 偏好）的第一项。
 * 无存储/坏数据/空导航时回退到默认顺序第一项（文章管理 /admin/posts）。
 */
export function firstAdminNavPath(
  storage: AdminNavStorage | null | undefined,
  items: AdminNavItem[] = ADMIN_NAV_ITEMS,
): string {
  const prefs = loadAdminNavPrefs(storage, items)
  return orderedAdminNavItems(prefs, items)[0]?.to ?? items[0]?.to ?? '/admin/posts'
}
