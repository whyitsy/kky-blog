import { createRouter, createWebHistory } from 'vue-router'
import { useAuthStore } from '@/stores/auth'
import { useSiteStore } from '@/stores/site'
import { formatDocumentTitle } from '@/utils/documentTitle'
import { progressDone, progressFail, progressStart } from '@/utils/progress'
import { DEFAULT_SITE_NAME } from '@/utils/site'
import type { UserRole } from '@/types'

declare module 'vue-router' {
  interface RouteMeta {
    /** 需要登录 */
    requiresAuth?: boolean
    /** 允许的角色；不填则任何已登录用户都可访问 */
    roles?: UserRole[]
    /** 仅未登录可访问（登录/注册页），已登录会被送回首页 */
    guestOnly?: boolean
    /** 浏览器标签页标题的页面部分；不填则只显示站点名 */
    title?: string
  }
}

const router = createRouter({
  history: createWebHistory(),
  routes: [
    // 公开站点：统一使用 DefaultLayout（NavBar + Footer + 搜索弹窗）
    {
      path: '/',
      component: () => import('@/layouts/DefaultLayout.vue'),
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
        {
          path: '',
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
        // `/admin` 默认页仍是文章管理（上面 path:'' 未改动）。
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

  ],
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

/**
 * 顶部加载进度：接入路由生命周期。
 *
 * 必须**第一个**注册 beforeEach —— 后面的守卫可能 redirect，先起条才不会漏掉
 * 「/admin → /login」这种被重定向的切换。afterEach 在最终导航落定后收尾；
 * 懒加载 chunk 失败等错误由 onError 收尾为警示色。
 */
router.beforeEach(() => {
  progressStart()
})

router.afterEach((to) => {
  progressDone()

  // 每次导航都重设标题：文章详情会在加载完成后覆盖成文章标题，
  // 但离开详情页时必须有别的页面把它改回来，否则 tab 会一直停在上一篇文章上。
  // 站点名优先用后台配置，配置还没加载完时退回构建期默认值。
  const site = useSiteStore()
  document.title = formatDocumentTitle(
    to.meta.title,
    site.config?.siteName || DEFAULT_SITE_NAME,
  )
})

router.onError(() => {
  progressFail()
})

/**
 * 路由守卫。
 *
 * 重要：这只是**前端体验**控制，可被绕过（改 JS 即可）。
 * 真正的安全边界在后端 —— 所有受保护操作后端都会再校验一次角色与资源归属。
 *
 * 关于 `to.meta`：Vue Router 会把**匹配链上所有记录的 meta 合并**到 `to.meta`
 * （父路由的 `requiresAuth` 对子路由同样有效），因此这里不需要自己遍历 `to.matched`。
 * 实测：`/admin/posts/abc/edit` 解析出的 `meta.requiresAuth === true`。
 */
router.beforeEach((to) => {
  const auth = useAuthStore()

  // 本地已知过期：先记下「这次是因为过期」，再清干净。
  //
  // 顺序很重要：`clear()` 会把 expiresAt 抹掉，之后再问「是不是过期了」永远是 false。
  // 必须先取快照。
  //
  // 为什么要在这里清：`isAuthenticated` 已叠加 `!isExpired`（守卫不会再放行），
  // 这里顺手把 localStorage 里的残留 token 也抹掉，避免每次导航重复判断。
  const wasExpired = auth.isExpired
  if (wasExpired) {
    auth.clear()
  }

  // 仅未登录可访问（登录页）：已登录则送回各自首页
  if (to.meta.guestOnly && auth.isAuthenticated) {
    return auth.isAdmin ? { name: 'admin-posts' } : { name: 'my-posts' }
  }

  if (!to.meta.requiresAuth) return true

  if (!auth.isAuthenticated) {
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
    return auth.isAdmin ? { name: 'admin-posts' } : { name: 'my-posts' }
  }

  return true
})

export default router
