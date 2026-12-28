/**
 * 公开页数据读取 composable。
 *
 * 路由守卫在导航提交前已经把数据写进 page-data store（SSR 渲染前 / 客户端站内跳转）；
 * 视图这里只做响应式读取，并保留一个 mounted 兜底（极端情况下首次进入未命中数据时补加载）。
 */
import { computed, onMounted } from 'vue'
import { useRoute } from 'vue-router'
import { getActivePinia } from 'pinia'
import { usePageDataStore } from '@/stores/pageData'
import { routeDataKey } from '@/ssr/routeKeys'
import { ensureRouteData } from '@/ssr/routeData'
import type { RouteDataEntry } from '@/ssr/types'

export function useCurrentPageEntry() {
  const route = useRoute()
  const store = usePageDataStore()
  const key = computed(() => routeDataKey(route))
  const entry = computed<RouteDataEntry | undefined>(() => store.get(key.value))
  const loading = computed(() => entry.value === undefined)
  const notFound = computed(() => entry.value?.status === 'not-found')
  const loadFailed = computed(() => entry.value?.status === 'error')

  async function reload() {
    const pinia = getActivePinia()
    if (!pinia) return
    await ensureRouteData(pinia, route, { force: true, isServer: false })
  }

  onMounted(() => {
    if (!entry.value) void reload()
  })

  return { route, entry, key, loading, notFound, loadFailed, reload }
}

/** 读取 `{ status:'ok', data }` 的类型化数据；非 ok 时为 null */
export function usePageData<T>() {
  const ctx = useCurrentPageEntry()
  const data = computed<T | null>(() => {
    if (ctx.entry.value?.status !== 'ok') return null
    return (ctx.entry.value.data ?? null) as T | null
  })
  return { ...ctx, data }
}
