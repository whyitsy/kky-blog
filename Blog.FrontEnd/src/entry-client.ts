/**
 * 浏览器入口：hydration 或纯客户端渲染（后台 SPA）。
 *
 * 所有浏览器副作用都只在这里执行：
 *   · 主题 Cookie/localStorage 迁移与首屏属性应用；
 *   · auth 会话恢复、http 401 接线、token 到期登出；
 *   · 快捷键、第一方匿名埋点 installAnalytics（SSR 阶段不会执行，因此不会重复 page_view）。
 */
import { createHead } from '@unhead/vue/client'
import { createBlogApp, type InitialBootstrapState, type ThemePreference } from './app'
import { useSearchStore } from './stores/app'
import { useAuthStore, configureAuthExpiry } from './stores/auth'
import { configureHttp, ErrorCode, ApiError } from './api/http'
import { installAnalytics, resolveAnalyticsEnabled } from './utils/analytics'
import { resolveBrowserThemePreference } from './ui/runtime/store'
import type { BootstrapState } from './ssr/state'
import { resolveClientHydration } from './ssr/hydration'

declare global {
  interface Window {
    __BLOG_SSR__?: BootstrapState
  }
}

const ssrState = typeof window !== 'undefined' ? window.__BLOG_SSR__ : undefined
const browserTheme = resolveBrowserThemePreference()

/**
 * 服务端按 Cookie 渲染的主题必须与浏览器 hydrate 时的主题一致，否则会出现
 * hydration mismatch（服务端渲染 aurora、浏览器却按 paper 渲染）。
 * 旧版只把主题存在 localStorage：内联脚本已同步写入 Cookie，但本次 SSR 仍按默认主题渲染，
 * 因此这一次用客户端渲染接管（内容数据仍复用 SSR 首屏状态），之后请求 SSR 就会按 Cookie 命中。
 */
const hydration = resolveClientHydration(ssrState?.theme, browserTheme)
const shouldHydrate = Boolean(ssrState) && hydration.hydrate
const themePreference: ThemePreference = hydration.theme

const initialState: InitialBootstrapState | undefined = ssrState
  ? {
      site: ssrState.site as InitialBootstrapState['site'],
      pageData: ssrState.pageData,
      runtime: ssrState.runtime
        ? {
            publicBaseUrl: ssrState.runtime.publicBaseUrl,
            visualSeed: ssrState.runtime.visualSeed,
            nowIso: ssrState.runtime.nowIso,
          }
        : undefined,
      theme: ssrState.theme,
    }
  : undefined

const head = createHead()
const { app, pinia, router, theme } = createBlogApp({
  mode: 'client',
  hydrate: shouldHydrate,
  head,
  themePreference,
  initialState,
})

// 主题 DOM 属性与持久化：服务端已写好 html 属性；这里应用当前主题并确保
// Cookie/localStorage 写入（旧版仅 localStorage 的用户也会补上 Cookie，供下次 SSR 命中）。
theme.apply()
theme.persist()

// ---------------------------------------------------------------- 认证接线
const auth = useAuthStore(pinia)

// ---------------------------------------------------------------- 匿名埋点接线
// 必须在 app.use(router) 启动初始导航之前安装：这样首个公开页的数据就绪后
// 才能进入统一的 page_view/page_leave 状态机。SSR 阶段此入口不会执行；浏览器 hydrate 后
// 由视图在数据就绪时上报一次 page_view（不会因 SSR 重复）。
installAnalytics(router, {
  enabled: resolveAnalyticsEnabled(import.meta.env.VITE_ANALYTICS_ENABLED, import.meta.env.PROD),
  isAuthenticated: () => auth.isAuthenticated(),
})

app.use(router)

// http 层不直接依赖 store/router（避免循环引用），由这里注入取值与 401 处理
configureHttp({
  getToken: () => auth.token,
  onUnauthorized: () => {
    // 已经在登录页时不要跳转，否则会把「密码错误」提示冲掉
    const onLoginPage = router.currentRoute.value.meta.guestOnly === true
    const hadSession = Boolean(auth.token)
    auth.clear()
    if (!onLoginPage) {
      const returnUrl = router.currentRoute.value.fullPath
      void router.replace({
        name: 'login',
        query: {
          ...(returnUrl !== '/' ? { returnUrl } : {}),
          // 请求 401 通常意味着 token 已过期/被服务端作废；给登录页一个明确解释
          ...(hadSession ? { reason: 'expired' } : {}),
        },
      })
    }
  },
})

// token 到期时主动跳登录页（用户停在页面上不动也能被送走）。
// 与 onUnauthorized 的区别：这条不依赖任何请求，而 onUnauthorized 要等某个 API 返回 401。
configureAuthExpiry(() => {
  if (router.currentRoute.value.meta.guestOnly === true) return

  const returnUrl = router.currentRoute.value.fullPath
  void router.replace({
    name: 'login',
    query: returnUrl !== '/' ? { returnUrl, reason: 'expired' } : { reason: 'expired' },
  })
})

// 搜索弹窗的全局快捷键（Ctrl/Cmd + K）
window.addEventListener('keydown', (e) => {
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
    e.preventDefault()
    useSearchStore(pinia).show()
  }
})

// 启动时恢复会话（本地有 token 则向后端确认一次，失败即清理）；同时等待初始路由数据
// （SSR 水合时通常已由首屏状态命中，纯 SPA 时由路由守卫先加载公开数据）。
const routerReady = router.isReady()
void Promise.all([auth.restore(), routerReady]).finally(() => {
  app.mount('#app')
})

export { ApiError, ErrorCode }
