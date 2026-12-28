import { defineStore } from 'pinia'
import type { RouteDataEntry } from '@/ssr/types.ts'

/**
 * 公开路由数据缓存（SSR 与浏览器共用）。
 *
 * SSR 守卫在渲染前把每个公开路由的数据放进来，并随 HTML 序列化到客户端；
 * 浏览器首次导航命中同一 key 时直接复用（不重复请求、hydration 不闪加载态）；
 * 站内跳转由路由守卫先加载完再提交路由，组件只读这里的结果。
 */
export const usePageDataStore = defineStore('page-data', {
  state: () => ({
    entries: {} as Record<string, RouteDataEntry>,
  }),
  actions: {
    get(key: string): RouteDataEntry | undefined {
      return this.entries[key]
    },
    set(key: string, entry: RouteDataEntry) {
      this.entries[key] = entry
    },
    hydrate(entries: Record<string, RouteDataEntry> | undefined | null) {
      this.entries = entries ? { ...entries } : {}
    },
  },
})
