/**
 * 路由数据守卫的共享实现：SSR 与浏览器站内导航都走这里。
 *
 * 一次导航同时等待「站点配置/社交链接/统计」与「当前公开页数据」，成功后写入 Pinia；
 * 组件只从 store 读结果，因此：
 *   · SSR 渲染前数据已就绪，HTML 是完整内容而不是骨架屏；
 *   · SSR 把 store 序列化给客户端，首次 hydrate 命中同一 key 不再请求、不闪加载态；
 *   · 站内跳转在路由提交前加载完成，失败时写入 error 状态（SSR 返回 5xx、客户端显示错误态）。
 */
import type { Pinia } from 'pinia'
import type { RouteLocationNormalized } from 'vue-router'
import { useSiteStore } from '@/stores/site'
import { usePageDataStore } from '@/stores/pageData'
import { routeDataKey } from './routeKeys.ts'
import { loadRouteData } from './loaders.ts'

export interface EnsureRouteDataOptions {
  /** SSR 阶段（严格加载站点配置；失败即整页 5xx） */
  isServer?: boolean
  /** 强制重新加载（重试按钮） */
  force?: boolean
  /** 覆盖站点配置是否严格加载（默认跟随 isServer） */
  strictSite?: boolean
}

export async function ensureRouteData(
  pinia: Pinia,
  route: RouteLocationNormalized,
  options: EnsureRouteDataOptions = {},
): Promise<void> {
  if (route.meta.public !== true) return

  const site = useSiteStore(pinia)
  const pageData = usePageDataStore(pinia)
  const key = routeDataKey(route)

  if (!options.force && pageData.get(key)) return

  const strictSite = options.strictSite ?? options.isServer === true
  let siteError: unknown = null

  const siteTask = (async () => {
    if (site.loaded) return
    if (strictSite) {
      try {
        await site.ensureLoadedStrict()
      } catch (error) {
        siteError = error
      }
    } else {
      // 浏览器侧保持原行为：单项失败降级，不阻塞页面
      await site.ensureLoaded()
    }
  })()

  const pageTask = loadRouteData(route)

  const [, entry] = await Promise.all([siteTask, pageTask])

  if (siteError) {
    console.error(
      '[ssr-data] 加载站点配置失败：',
      siteError instanceof Error ? siteError.message : siteError,
    )
    pageData.set(key, { status: 'error' })
    return
  }
  pageData.set(key, entry)
}
