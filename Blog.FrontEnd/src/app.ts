/**
 * 应用工厂：SSR 与浏览器入口共用（每个请求 / 每次页面加载各自一份 App、Pinia、Router、Head）。
 *
 * 这里只做与环境无关的装配：
 *   · createSSRApp（hydrate/服务端）或 createApp（纯客户端 SPA）；
 *   · Pinia + 首屏状态恢复（站点配置、公开页数据、运行时配置、主题偏好）；
 *   · head 管理器、typewriter 指令；
 *   · 每实例新 router（history 由调用方按环境注入）。
 * 浏览器专属副作用（auth 恢复、http 401 接线、快捷键、analytics 安装）在 entry-client.ts。
 */
import { createApp, createSSRApp, type App } from 'vue'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory, createWebHistory } from 'vue-router'
import type { VueHeadClient } from '@unhead/vue'
import '@/ui'
import AppRoot from './App.vue'
import { createAppRouter } from './router'
import { typewriter } from './directives/typewriter'
import { useThemeStore } from '@/ui'
import { useRuntimeStore } from '@/stores/runtime'
import { useSiteStore, type SiteSnapshot } from '@/stores/site'
import { usePageDataStore } from '@/stores/pageData'
import type { RouteDataEntry } from '@/ssr/types'

export interface ThemePreference {
  themeId: string
  modeId: string
}

export interface InitialBootstrapState {
  site?: Partial<SiteSnapshot>
  pageData?: Record<string, RouteDataEntry>
  runtime?: {
    publicBaseUrl?: string
    visualSeed?: number
    nowIso?: string
  }
  theme?: Partial<ThemePreference>
}

export interface CreateBlogAppOptions {
  mode: 'server' | 'client'
  /** true：客户端用 SSR HTML hydration；false：纯客户端渲染（后台 SPA / 主题不一致时接管） */
  hydrate: boolean
  head: VueHeadClient<any, any>
  /** 服务端渲染时的规范域名（SITE_PUBLIC_BASE_URL）；客户端可省略，从 initialState 恢复 */
  publicBaseUrl?: string
  themePreference: ThemePreference
  initialState?: InitialBootstrapState
  /** 服务端每请求生成一次视觉随机种子（客户端 hydration 从 initialState 恢复） */
  visualSeed?: number
  /** 服务端渲染时刻（ISO）；客户端 hydration 从 initialState 恢复 */
  nowIso?: string
}

function randomSeed(): number {
  return Math.floor(Math.random() * 0x7fffffff)
}

export function createBlogApp(options: CreateBlogAppOptions) {
  const app: App = options.hydrate ? createSSRApp(AppRoot) : createApp(AppRoot)
  const pinia = createPinia()
  app.use(pinia)
  setActivePinia(pinia)
  app.use(options.head as never)
  app.directive('typewriter', typewriter)

  // ---------------------------------------------------------------- 运行时配置
  const runtime = useRuntimeStore(pinia)
  if (options.mode === 'server') {
    runtime.hydrate({
      publicBaseUrl: options.publicBaseUrl ?? '',
      visualSeed: options.visualSeed ?? randomSeed(),
      nowIso: options.nowIso ?? new Date().toISOString(),
      hydratedFromSsr: false,
    })
  } else if (options.initialState?.runtime) {
    runtime.hydrate({
      publicBaseUrl: options.initialState.runtime.publicBaseUrl ?? options.publicBaseUrl ?? '',
      visualSeed: options.initialState.runtime.visualSeed ?? randomSeed(),
      nowIso: options.initialState.runtime.nowIso ?? new Date().toISOString(),
      hydratedFromSsr: true,
    })
  } else {
    const origin = typeof window !== 'undefined' ? window.location.origin : ''
    runtime.hydrate({
      publicBaseUrl: options.publicBaseUrl ?? origin,
      visualSeed: options.visualSeed ?? randomSeed(),
      nowIso: options.nowIso ?? new Date().toISOString(),
      hydratedFromSsr: false,
    })
  }

  // ---------------------------------------------------------------- 首屏状态恢复
  if (options.initialState?.site) {
    useSiteStore(pinia).hydrate(options.initialState.site)
  }
  if (options.initialState?.pageData) {
    usePageDataStore(pinia).hydrate(options.initialState.pageData)
  }

  // ---------------------------------------------------------------- 主题（Cookie / SSR 快照）
  const theme = useThemeStore(pinia)
  theme.setPreference(options.themePreference.themeId, options.themePreference.modeId)

  // ---------------------------------------------------------------- 路由（每请求/每应用一份）
  const history = options.mode === 'server' ? createMemoryHistory() : createWebHistory()
  const router = createAppRouter({ history, pinia, isServer: options.mode === 'server' })

  return { app, pinia, router, theme, runtime }
}
