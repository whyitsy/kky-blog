/**
 * 后台左侧导航与高亮/标题计算（纯函数，便于测试最长匹配逻辑）。
 *
 * 注意：`/admin/posts`（文章管理）与 `/admin/analytics`（数据看板）都是前缀项，
 * 必须用「最长匹配」决定高亮与页面标题，否则访问 /admin/analytics/content
 * 会被较短的导航项抢先命中。`/admin` 本身是入口路由：由路由守卫按当前侧栏
 * 顺序（localStorage 偏好）跳转到排行第一的功能页。
 */

export interface AdminNavItem {
  to: string
  label: string
  icon: string
  /** 二级页面（如 /admin/posts/new、/admin/analytics/content）需要前缀匹配才能保持高亮 */
  prefix?: boolean
}

export const ADMIN_NAV_ITEMS: AdminNavItem[] = [
  { to: '/admin/posts', label: '文章管理', icon: 'M4 5h16M4 12h16M4 19h10', prefix: true },
  { to: '/admin/analytics', label: '数据看板', icon: 'M3 3v18h18M7 16l4-6 4 4 4-8', prefix: true },
  { to: '/admin/categories', label: '分类管理', icon: 'M4 6h6v6H4zM14 6h6v6h-6zM4 16h6v4H4zM14 16h6v4h-6z' },
  { to: '/admin/authors', label: '作者管理', icon: 'M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8Zm13 10v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75' },
  { to: '/admin/collections', label: '专栏管理', icon: 'M4 19.5A2.5 2.5 0 0 1 6.5 17H20M6.5 2H20v20H6.5A2.5 2.5 0 0 1 4 19.5v-15A2.5 2.5 0 0 1 6.5 2Z' },
  { to: '/admin/tags', label: '标签管理', icon: 'M20.6 13.4 12 22l-9-9V4h9l8.6 8.6a1 1 0 0 1 0 1.4ZM7.5 7.5h.01' },
  { to: '/admin/users', label: '账号管理', icon: 'M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8Zm14 10v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75' },
  { to: '/admin/security', label: '账号安全', icon: 'M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10Zm-3-10 2 2 4-4' },
  { to: '/admin/site', label: '网站配置', icon: 'M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6ZM19.4 15a1.7 1.7 0 0 0 .3 1.9l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-2.9 1.2v.2a2 2 0 1 1-4 0v-.1a1.7 1.7 0 0 0-1.1-1.6 1.7 1.7 0 0 0-1.9.4l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0-1.2-2.9H3a2 2 0 1 1 0-4h.1A1.7 1.7 0 0 0 4.7 9a1.7 1.7 0 0 0-.4-1.9l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.9.3H9a1.7 1.7 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.9-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.9V9a1.7 1.7 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.5 1Z' },
]

export function isAdminNavActive(item: AdminNavItem, path: string): boolean {
  return item.prefix ? path === item.to || path.startsWith(`${item.to}/`) : path === item.to
}

/** 最长匹配：/admin/analytics/content → 数据看板；/admin/posts/new → 文章管理；/admin 本身无导航项（入口路由） */
export function resolveCurrentAdminNav(path: string): AdminNavItem | null {
  const matched = ADMIN_NAV_ITEMS.filter((item) => isAdminNavActive(item, path))
  if (matched.length === 0) return null
  return matched.reduce((longest, item) => (item.to.length > longest.to.length ? item : longest))
}

export function resolveAdminTitle(path: string): string {
  return resolveCurrentAdminNav(path)?.label ?? '管理后台'
}
