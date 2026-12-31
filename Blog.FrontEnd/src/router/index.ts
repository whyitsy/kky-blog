import type { Pinia } from 'pinia'
import {
  createRouter,
  type RouteRecordRaw,
  type Router,
  type RouterHistory,
} from 'vue-router'
import { useAuthStore } from '@/stores/auth'
import { progressDone, progressFail, progressStart } from '@/utils/progress'
import { ensureRouteData } from '@/ssr/routeData'
import { isLegacyFilterQuery } from '@/ssr/routeKeys'
import { firstAdminNavPath } from '@/utils/adminNavPreferences'
import type { UserRole } from '@/types'

/** 后台入口 `/admin` 的目标：当前侧栏顺序（localStorage）第一项；SSR/无存储时回退默认首项 */
function resolveAdminHomePath(): string {
  if (typeof window === 'undefined') return firstAdminNavPath(null)
  try {
    return firstAdminNavPath(window.localStorage)
  } catch {
    return firstAdminNavPath(null)
  }
}

declare module 'vue-router' {
  interface RouteMeta {
    /** 需要登录 */
    requiresAuth?: boolean
    /** 允许的角色；不填则任何已登录用户都可访问 */
    roles?: UserRole[]
    /** 仅未登录可访问（登录/注册页），已登录会被送回首页 */
    guestOnly?: boolean
    /** 浏览器标签页标题的页面部分；不填则只显示站点名（head 管理器读取） */
    title?: string
    /** 公开页（由 SSR 渲染并加载公开数据）；后台/登录/作者区不标记 */
    public?: boolean
  }
}

/**
 * 路由工厂：每个请求（SSR）/每次应用启动（浏览器）都创建一个新 router。
 *
 * 旧实现是模块级单例：顶层 `createWebHistory()`、`useAuthStore()`、进度条、
 * `document.title` 都在导入时/守卫里直接依赖浏览器环境。现在：
 *   · 路由表保持同一份；
 *   · history 由入口注入（服务端 memory history，浏览器 web history）；
 *   · 进度条、登录态守卫、root 守卫只在浏览器执行；
 *   · 公开页数据预取在两个环境都执行（服务端用于 SSR，浏览器用于站内跳转）；
 *   · 标题/meta/canonical/JSON-LD 统一交给 App.vue 的 head 管理器，这里不再写 document.title。
 */
export interface CreateAppRouterOptions {
  history: RouterHistory
  pinia: Pinia
  isServer: boolean
}

export function createRoutes(): RouteRecordRaw[] {
  return [
    // 公开站点：统一使用 DefaultLayout（NavBar + Footer + 搜索弹窗）
    {
      path: '/',
      component: () => import('@/layouts/DefaultLayout.vue'),
      meta: { public: true },
      children: [
        { path: '', name: 'home', component: () => import('@/views/HomeView.vue') },
        {
          // 公开文章统一使用规范 slug 地址；旧 /post/{guid} 不再作为公开页面（不做 301）
          path: 'post/:slug',
          name: 'post-detail',
          component: () => import('@/views/PostDetailView.vue'),
          meta: { title: '文章' },
        },
        {
          path: 'tags',
          name: 'tags',
          component: () => import('@/views/TagsView.vue'),
          meta: { title: '标签' },
        },
        {
          path: 'tags/:slug',
          name: 'tag-detail',
          component: () => import('@/views/TaxonomyDetailView.vue'),
          meta: { title: '标签' },
        },
        {
          path: 'categories',
          name: 'categories',
          component: () => import('@/views/CategoriesView.vue'),
          meta: { title: '分类' },
        },
        {
          path: 'categories/:slug',
          name: 'category-detail',
          component: () => import('@/views/TaxonomyDetailView.vue'),
          meta: { title: '分类' },
        },
        {
          path: 'archive',
          name: 'archive',
          component: () => import('@/views/ArchiveView.vue'),
          meta: { title: '归档' },
        },
        {
          path: 'posts',
          name: 'post-list',
          component: () => import('@/views/PostListView.vue'),
          meta: { title: '文章列表' },
        },
        {
          path: 'collections',
          name: 'collections',
          component: () => import('@/views/CollectionListView.vue'),
          meta: { title: '专栏' },
        },
        {
          path: 'collections/:slug',
          name: 'collection-detail',
          component: () => import('@/views/CollectionDetailView.vue'),
          meta: { title: '专栏' },
        },
        {
          path: 'privacy',
          name: 'privacy',
          component: () => import('@/views/PrivacyView.vue'),
          meta: { title: '隐私与统计' },
        },
        // 404 放在公开站布局内：主题化后的 404 也能带导航/页脚（主题的 not-found 页面）
        {
          path: ':pathMatch(.*)*',
          name: 'not-found',
          component: () => import('@/views/NotFoundView.vue'),
          meta: { title: '页面不存在' },
        },
      ],
    },

    // 认证页：极简独立布局（不套 NavBar/Footer/AdminLayout）
    // 管理员与作者共用同一个登录页，登录后按返回的 role 跳转
    {
      path: '/login',
      name: 'login',
      component: () => import('@/views/auth/LoginView.vue'),
      meta: { guestOnly: true, title: '登录' },
    },

    // 第三方授权回调落地页：用 HttpOnly 一次性票据换 JWT 后按角色/returnUrl 跳转。
    // 不能设 guestOnly：此时本地还没有 token，但页面本身要执行换票逻辑。
    {
      path: '/auth/callback',
      name: 'auth-callback',
      component: () => import('@/views/auth/ExternalCallbackView.vue'),
      meta: { title: '登录中' },
    },

    // 作者工作区：需要登录，Admin 也可进入（便于帮作者处理）
    {
      path: '/me',
      component: () => import('@/layouts/AuthorLayout.vue'),
      meta: { requiresAuth: true, roles: ['Author', 'Admin'] },
      children: [
        {
          path: '',
          name: 'my-posts',
          component: () => import('@/views/me/MyPostListView.vue'),
          meta: { title: '我的文章' },
        },
        {
          path: 'posts/new',
          name: 'my-post-new',
          component: () => import('@/views/me/MyPostNewView.vue'),
          meta: { title: '新建文章' },
        },
        {
          path: 'posts/:id/edit',
          name: 'my-post-edit',
          component: () => import('@/views/me/MyPostEditView.vue'),
          meta: { title: '编辑文章' },
        },
        {
          path: 'profile',
          name: 'my-profile',
          component: () => import('@/views/me/MyProfileView.vue'),
          meta: { title: '个人资料' },
        },
      ],
    },

    // 管理后台：独立 AdminLayout，仅管理员
    {
      path: '/admin',
      component: () => import('@/layouts/AdminLayout.vue'),
      meta: { requiresAuth: true, roles: ['Admin'] },
      children: [
        // `/admin` 是入口路由：守卫按侧栏当前顺序跳转到排行第一的功能页。
        // 这里的组件仅作极端兜底（正常不会渲染）。
        {
          path: '',
          name: 'admin-home',
          component: () => import('@/views/AdminPostListView.vue'),
          meta: { title: '管理后台' },
        },
        {
          path: 'posts',
          name: 'admin-posts',
          component: () => import('@/views/AdminPostListView.vue'),
          meta: { title: '文章管理' },
        },
        {
          path: 'posts/new',
          name: 'admin-post-new',
          component: () => import('@/views/AdminPostNewView.vue'),
          meta: { title: '新建文章' },
        },
        {
          path: 'posts/:id/edit',
          name: 'admin-post-edit',
          component: () => import('@/views/AdminPostEditView.vue'),
          meta: { title: '编辑文章' },
        },
        {
          path: 'categories',
          name: 'admin-categories',
          component: () => import('@/views/AdminCategoryListView.vue'),
          meta: { title: '分类管理' },
        },
        {
          path: 'tags',
          name: 'admin-tags',
          component: () => import('@/views/AdminTagListView.vue'),
          meta: { title: '标签管理' },
        },
        {
          path: 'users',
          name: 'admin-users',
          component: () => import('@/views/AdminUserListView.vue'),
          meta: { title: '账号管理' },
        },
        {
          path: 'authors',
          name: 'admin-authors',
          component: () => import('@/views/AdminAuthorListView.vue'),
          meta: { title: '作者管理' },
        },
        {
          path: 'collections',
          name: 'admin-collections',
          component: () => import('@/views/AdminCollectionListView.vue'),
          meta: { title: '专栏管理' },
        },
        {
          path: 'site',
          name: 'admin-site',
          component: () => import('@/views/AdminSiteConfigView.vue'),
          meta: { title: '网站配置' },
        },
        {
          path: 'security',
          name: 'admin-security',
          component: () => import('@/views/AdminSecurityView.vue'),
          meta: { title: '账号安全' },
        },
        // 数据看板：7 个页签用子路由（可收藏、可后退）；每个页签懒加载，
        // ECharts 只由页签内的图表组件动态 import，不进公开站主包。
        {
          path: 'analytics',
          component: () => import('@/views/admin/analytics/AdminAnalyticsView.vue'),
          meta: { title: '数据看板' },
          redirect: { name: 'admin-analytics-overview' },
          children: [
            {
              path: '',
              redirect: { name: 'admin-analytics-overview' },
            },
            {
              path: 'overview',
              name: 'admin-analytics-overview',
              component: () => import('@/views/admin/analytics/OverviewTab.vue'),
              meta: { title: '数据看板 · 总览' },
            },
            {
              path: 'content',
              name: 'admin-analytics-content',
              component: () => import('@/views/admin/analytics/ContentTab.vue'),
              meta: { title: '数据看板 · 内容' },
            },
            {
              path: 'traffic',
              name: 'admin-analytics-traffic',
              component: () => import('@/views/admin/analytics/TrafficTab.vue'),
              meta: { title: '数据看板 · 流量' },
            },
            {
              path: 'audience',
              name: 'admin-analytics-audience',
              component: () => import('@/views/admin/analytics/AudienceTab.vue'),
              meta: { title: '数据看板 · 读者' },
            },
            {
              path: 'search',
              name: 'admin-analytics-search',
              component: () => import('@/views/admin/analytics/SearchTab.vue'),
              meta: { title: '数据看板 · 搜索' },
            },
            {
              path: 'seo',
              name: 'admin-analytics-seo',
              component: () => import('@/views/admin/analytics/SeoTab.vue'),
              meta: { title: '数据看板 · SEO' },
            },
            {
              path: 'ops',
              name: 'admin-analytics-ops',
              component: () => import('@/views/admin/analytics/OpsTab.vue'),
              meta: { title: '数据看板 · 运维与安全' },
            },
          ],
        },
      ],
    },
  ]
}

export function createAppRouter(options: CreateAppRouterOptions): Router {
  const { history, pinia, isServer } = options

  const router = createRouter({
    history,
    routes: createRoutes(),
    scrollBehavior(to, from, savedPosition) {
      // 浏览器前进/后退：回到离开时的位置
      if (savedPosition) return savedPosition
      // 带锚点的深链（例如从别处跳到 /#post-list）：滚到目标区块，
      // 顶部留出固定导航的高度，并给页面切换动画一点落定时间。
      if (to.hash) {
        return { el: to.hash, top: 80, behavior: 'smooth' }
      }
      // 首页翻页只改 query（路由组件会被复用，不会触发页面切换）：
      // 保留当前位置，由 HomePage 自己平滑滚回「最新文章」，否则会被这里的
      // `{ top: 0 }` 抢回去、直接跳回首屏 Hero。其它页面翻页/筛选仍回到顶部。
      if (to.name === 'home' && from.name === 'home') return false
      return { top: 0 }
    },
  })

  // 顶部加载进度只在浏览器跑（SSR 阶段没有 DOM/计时器）
  if (!isServer) {
    router.beforeEach(() => {
      progressStart()
    })
  }

  /**
   * 旧筛选 query 处理 + 浏览器登录态守卫。
   *
   * 旧 `/posts?categoryId=...` / `?tagId=...` 等筛选 URL 按裁定不再维护、不做 301，
   * 统一按 404 呈现：改写为同 URL 的 catch-all 路由（path/query 不变），
   * SSR 返回 404 状态页，客户端导航也渲染同一个 404 视图。
   */
  router.beforeEach((to) => {
    if (isLegacyFilterQuery(to)) {
      return {
        name: 'not-found',
        params: { pathMatch: to.path === '/' ? [] : to.path.slice(1).split('/') },
        query: to.query,
        hash: to.hash,
        replace: true,
      }
    }

    if (isServer) return true

    const auth = useAuthStore(pinia)

    // 本地已知过期：先记下「这次是因为过期」，再清干净。
    const wasExpired = auth.isExpired()
    if (wasExpired) {
      auth.clear()
    }

    // 仅未登录可访问（登录页）：已登录则送回各自首页
    if (to.meta.guestOnly && auth.isAuthenticated()) {
      return auth.isAdmin ? { path: resolveAdminHomePath() } : { name: 'my-posts' }
    }

    if (!to.meta.requiresAuth) return true

    if (!auth.isAuthenticated()) {
      // 只有一个登录页：无论是 /admin 还是 /me 都回到它，登录后按角色落地
      return {
        name: 'login',
        query: {
          returnUrl: to.fullPath,
          // 过期与「从未登录」给不同提示
          ...(wasExpired ? { reason: 'expired' } : {}),
        },
      }
    }

    const allowed = to.meta.roles
    if (allowed && auth.role && !allowed.includes(auth.role)) {
      // 已登录但角色不足：回到自己的地盘，而不是报错页
      return auth.isAdmin ? { path: resolveAdminHomePath() } : { name: 'my-posts' }
    }

    // 后台入口 `/admin`：登录与角色校验通过后，按当前侧栏排序跳到排行第一的功能页。
    // 放在认证之后，未登录访问 /admin 时 returnUrl 仍保留 /admin，登录后再按当前排序落地。
    if (to.name === 'admin-home') {
      return { path: resolveAdminHomePath(), replace: true }
    }

    return true
  })

  if (!isServer) {
    router.afterEach(() => {
      progressDone()
    })
    router.onError(() => {
      progressFail()
    })
  }

  /**
   * 公开页数据预取：SSR 与浏览器都在路由提交前等待（服务端用 memory history 的
   * 初始导航触发同一段代码）。只对 meta.public 的路由执行；后台/登录不加载公开数据。
   */
  router.beforeResolve(async (to) => {
    await ensureRouteData(pinia, to, { isServer })
    return true
  })

  return router
}
