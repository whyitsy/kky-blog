import { createApp } from 'vue'
import { createPinia } from 'pinia'
import App from './App.vue'
import router from './router'
// UI 层必须先于应用初始化：注入 foundation 样式并注册内置主题
import '@/ui'
import { useThemeStore } from '@/ui'
import { useSearchStore } from './stores/app'
import { useAuthStore, configureAuthExpiry } from './stores/auth'
import { configureHttp, ErrorCode, ApiError } from './api/http'
import { typewriter } from './directives/typewriter'
import { installAnalytics, resolveAnalyticsEnabled } from './utils/analytics'

const app = createApp(App)
const pinia = createPinia()

app.use(pinia)
app.directive('typewriter', typewriter)

// 应用持久化主题（默认主题/模式来自 VITE_DEFAULT_THEME / VITE_DEFAULT_COLOR_MODE）
useThemeStore().apply()

// ---------------------------------------------------------------- 认证接线
const auth = useAuthStore(pinia)

// ---------------------------------------------------------------- 匿名埋点接线
// 必须在 app.use(router) 启动初始导航**之前**安装：这样首个公开页的数据就绪后
// 才能进入统一的 page_view/page_leave 状态机。SSR 阶段 installAnalytics 直接 no-op。
// VITE_ANALYTICS_ENABLED 未设置时默认仅生产启用；本地联调可显式设为 true。
installAnalytics(router, {
  enabled: resolveAnalyticsEnabled(import.meta.env.VITE_ANALYTICS_ENABLED, import.meta.env.PROD),
  isAuthenticated: () => auth.isAuthenticated,
})

app.use(router)

// http 层不直接依赖 store/router（避免循环引用），由这里注入取值与 401 处理
configureHttp({
  getToken: () => auth.token,
  onUnauthorized: () => {
    // 已经在登录页时不要跳转，否则会把「密码错误」提示冲掉
    const onLoginPage = router.currentRoute.value.meta.guestOnly === true
    auth.clear()
    if (!onLoginPage) {
      const returnUrl = router.currentRoute.value.fullPath
      void router.replace({ name: 'login', query: returnUrl !== '/' ? { returnUrl } : {} })
    }
  },
})

// token 到期时主动跳登录页（用户停在页面上不动也能被送走）。
// 与 onUnauthorized 的区别：这条**不依赖任何请求**，
// 而 onUnauthorized 要等到某个 API 返回 401 才触发 —— 那时页面已经渲染出错误态了。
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

export { ApiError, ErrorCode }

// 启动时恢复会话（本地有 token 则向后端确认一次，失败即清理）
void auth.restore().finally(() => {
  app.mount('#app')
})
