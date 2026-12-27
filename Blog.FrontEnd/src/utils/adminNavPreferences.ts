/**
 * 后台侧栏导航偏好（顺序 + 显示/隐藏）的纯函数与浏览器安全读写。
 *
 * 设计要点：
 *   - 顺序与隐藏都以导航项的 `to` 标识保存（而不是下标），ADMIN_NAV_ITEMS 调整后不会错位；
 *   - 每次读取、写入、修改都会先 normalize：剔除未知项、去重，并按默认顺序补齐新增项，
 *     因此任何一次拖动/隐藏都不会让某个后台页面从配置里永久消失；
 *   - 持久化结构带版本号；损坏、旧版本或类型不对的数据一律回退默认，避免坏配置把侧栏搞空；
 *   - 模块顶层不访问 window/localStorage（SSR 与 node:test 导入安全），由调用方注入 Storage；
 *   - 隐藏只影响侧栏显示：路由、权限、高亮与 resolveAdminTitle 始终基于完整的 ADMIN_NAV_ITEMS。
 */
import { ADMIN_NAV_ITEMS, type AdminNavItem } from './adminNavigation.ts'

/** 仅保存当前浏览器侧栏偏好的 localStorage 键（无敏感信息） */
export const ADMIN_NAV_PREFS_STORAGE_KEY = 'blog-admin-nav-prefs'
/** 持久化结构版本；未来结构变更时递增并在 parse 中做兼容/回退 */
export const ADMIN_NAV_PREFS_VERSION = 1

export interface AdminNavPrefs {
  /** 全部导航项的 `to`（含隐藏项）；渲染侧栏时再按 hidden 过滤 */
  order: string[]
  /** 被隐藏的导航项 `to`；仍保留在 order 中，可随时重新显示 */
  hidden: string[]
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

function normalizeStringList(value: unknown, known: Set<string>): string[] | null {
  if (!Array.isArray(value)) return null
  const result: string[] = []
  const seen = new Set<string>()
  for (const entry of value) {
    if (typeof entry !== 'string' || !known.has(entry) || seen.has(entry)) continue
    seen.add(entry)
    result.push(entry)
  }
  return result
}

/**
 * 把任意来源的数据规范成合法偏好：
 *   - order 只保留已知且不重复的 `to`，再把缺失的已知项按 ADMIN_NAV_ITEMS 默认顺序补到末尾；
 *   - hidden 只保留已知且不重复的 `to`（顺序不影响语义，按 order 归一化后输出更稳定）。
 * 永不抛异常，输入非法时返回默认（全部显示、默认顺序）。
 */
export function normalizeAdminNavPrefs(
  raw: unknown,
  items: AdminNavItem[] = ADMIN_NAV_ITEMS,
): AdminNavPrefs {
  const known = new Set(defaultOrder(items))
  const defaults = defaultOrder(items)
  if (!raw || typeof raw !== 'object' || Array.isArray(raw)) {
    return { order: defaults, hidden: [] }
  }

  const record = raw as { order?: unknown; hidden?: unknown }
  const storedOrder = normalizeStringList(record.order, known)
  const order = storedOrder ? [...storedOrder] : []
  if (storedOrder) {
    for (const to of defaults) {
      if (!order.includes(to)) order.push(to)
    }
  } else {
    order.push(...defaults)
  }

  const hiddenRaw = normalizeStringList(record.hidden, known) ?? []
  const hiddenSet = new Set(hiddenRaw)
  // hidden 以完整 order 为基准输出，既稳定又能自动剔除未知项
  const hidden = order.filter((to) => hiddenSet.has(to))
  return { order, hidden }
}

/** 默认偏好：默认顺序、全部显示 */
export function resetAdminNavPrefs(items: AdminNavItem[] = ADMIN_NAV_ITEMS): AdminNavPrefs {
  return normalizeAdminNavPrefs(null, items)
}

/** 解析 localStorage 原始字符串；非法 JSON / 非对象 / 不支持的版本都回退默认 */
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
  // 兼容没有 version 字段的早期对象；明确写着其它版本时宁可回退默认也不猜测结构
  if (version !== undefined && version !== ADMIN_NAV_PREFS_VERSION) {
    return normalizeAdminNavPrefs(null, items)
  }
  return normalizeAdminNavPrefs(parsed, items)
}

/** 序列化为带版本的 JSON；写入前先规范化，避免把脏数据落盘 */
export function serializeAdminNavPrefs(
  prefs: AdminNavPrefs,
  items: AdminNavItem[] = ADMIN_NAV_ITEMS,
): string {
  const normalized = normalizeAdminNavPrefs(prefs, items)
  const record: AdminNavPrefsRecord = {
    version: ADMIN_NAV_PREFS_VERSION,
    order: normalized.order,
    hidden: normalized.hidden,
  }
  return JSON.stringify(record)
}

/**
 * 从存储读取偏好。storage 为空（SSR/隐私模式）或读取抛错时返回默认；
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
 * 保存偏好（先规范化再写）。写入失败（配额满/隐私模式禁写）不抛错，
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
      /* 写入失败不影响本次会话内的顺序/显示 */
    }
  }
  return normalized
}

/** 设置某个导航项在侧栏显示/隐藏；未知项忽略，隐藏不改变完整顺序 */
export function setHidden(
  prefs: AdminNavPrefs,
  to: string,
  hidden: boolean,
  items: AdminNavItem[] = ADMIN_NAV_ITEMS,
): AdminNavPrefs {
  const normalized = normalizeAdminNavPrefs(prefs, items)
  if (!normalized.order.includes(to)) return normalized
  const hiddenSet = new Set(normalized.hidden)
  if (hidden) hiddenSet.add(to)
  else hiddenSet.delete(to)
  return normalizeAdminNavPrefs(
    { order: normalized.order, hidden: normalized.order.filter((entry) => hiddenSet.has(entry)) },
    items,
  )
}

/**
 * 拖拽重排：把 fromTo 移动到 targetTo 的 before/after 位置。
 * 基于完整 order（含隐藏项）计算，隐藏项不会因可见项拖动而丢失。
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
  return normalizeAdminNavPrefs({ order, hidden: normalized.hidden }, items)
}

/**
 * 上移/下移（delta=-1/1）。面板里的触屏/键盘替代操作，也适用于隐藏项；
 * 首项上移、末项下移与未知项都是安全 no-op。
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
  return normalizeAdminNavPrefs({ order, hidden: normalized.hidden }, items)
}

/** 按偏好顺序返回全部导航项（含隐藏项），供“导航设置”面板列出 */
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

/** 按偏好顺序返回侧栏实际显示的导航项（过滤掉 hidden） */
export function visibleAdminNavItems(
  prefs: AdminNavPrefs,
  items: AdminNavItem[] = ADMIN_NAV_ITEMS,
): AdminNavItem[] {
  const normalized = normalizeAdminNavPrefs(prefs, items)
  const hidden = new Set(normalized.hidden)
  return orderedAdminNavItems(normalized, items).filter((item) => !hidden.has(item.to))
}
