/**
 * 公开路由数据键与旧筛选 query 判定（纯函数，Node 单测直接导入）。
 *
 * 路由守卫用同一个 key 判断「这次导航的数据是否已经加载过」：
 *   · SSR 渲染完成后把 entries 序列化给客户端，客户端首次导航命中同一 key 就不再请求；
 *   · 客户端站内跳转（含 ?page= / ?keyword= 变化）生成新 key，守卫会先加载再提交路由。
 */

import type { RouteLocationNormalized } from 'vue-router'
import { isPublicRouteName } from './types.ts'

type KeyRoute = Pick<RouteLocationNormalized, 'name' | 'params' | 'query'>

export function normalizePageQuery(value: unknown): number {
  const raw = Array.isArray(value) ? value[0] : value
  const num = Number(raw)
  if (!Number.isFinite(num) || num < 1) return 1
  return Math.floor(num)
}

/** 搜索关键词：去首尾空白；空串表示不是搜索页 */
export function normalizeKeywordQuery(value: unknown): string {
  if (Array.isArray(value)) value = value[0]
  return typeof value === 'string' ? value.trim() : ''
}

/** 读取字符串 query（数组取第一个） */
function queryString(value: unknown): string {
  if (Array.isArray(value)) value = value[0]
  return value === null || value === undefined ? '' : String(value)
}

/**
 * 旧筛选 query：裁定 A03/A05/C04/D02 —— 旧筛选 URL 不再维护、不做 301，按 404 处理。
 * 只识别公开 `/posts` 页面上的旧筛选参数；其它 query（UTM、未知参数）不影响。
 */
export function isLegacyFilterQuery(route: Pick<RouteLocationNormalized, 'name' | 'query'>): boolean {
  if (route.name !== 'post-list') return false
  const legacyKeys = ['categoryId', 'tagId', 'collectionId', 'authorId'] as const
  return legacyKeys.some((key) => route.query[key] !== undefined && route.query[key] !== '')
}

/** 稳定的路由数据 key：路由名 + slug + 与数据相关的 query（排序后） */
export function routeDataKey(route: KeyRoute): string {
  const name = typeof route.name === 'string' ? route.name : 'unknown'
  const slug = typeof route.params.slug === 'string' ? route.params.slug : ''
  const queryEntries = Object.entries(route.query)
    .map(([key, value]) => [key, queryString(value)] as const)
    .filter(([, value]) => value !== '')
    .sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))
  const qs = queryEntries.map(([key, value]) => `${key}=${value}`).join('&')
  return `${name}|${slug}|${qs}`
}

/** 该路由是否由公开页数据加载器处理（privacy / not-found 不需要 API 数据） */
export function routeNeedsPageData(name: unknown): boolean {
  return (
    isPublicRouteName(name) && name !== 'privacy' && name !== 'not-found'
  )
}
