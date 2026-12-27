/**
 * SSR 入口（由 Vite `--ssr` 构建，由 server/index.mjs 按请求调用）。
 *
 * 每个请求都新建 App / Pinia / Router / Head（createMemoryHistory），
 * 路由守卫加载公开页数据与站点配置 → 渲染 HTML → 导出 head 标签与首屏状态。
 * 不渲染后台/登录/作者区（返回 404 标记，由 Node 服务输出简单 404 页）。
 */
import { renderToString } from 'vue/server-renderer'
import { createHead, renderSSRHead } from '@unhead/vue/server'
// 预热 Markdown 渲染依赖（isomorphic-dompurify/jsdom、KaTeX、highlight.js）：
// 让加载成本落在服务启动阶段，而不是首个文章请求（冷启动首请求超时风险）。
import './utils/markdownCore'
import { createBlogApp } from './app'
import { resolveServerThemePreference, useThemeStore } from './ui/runtime/store'
import { usePageDataStore } from './stores/pageData'
import { useSiteStore } from './stores/site'
import { useRuntimeStore } from './stores/runtime'
import { routeDataKey } from './ssr/routeKeys'
import { resolveCurrentSeo } from './seo/current'
import { serializeBootstrapState, type BootstrapState } from './ssr/state'
import { DEFAULT_SITE_NAME } from './utils/site'

export interface SsrRenderOptions {
  /** 请求 URL（path + search），例如 `/post/hello?utm_source=x` */
  url: string
  /** 请求头 Cookie（只用于解析主题 Cookie，不转发给后端） */
  cookieHeader?: string
  /** SITE_PUBLIC_BASE_URL（由 Node 服务校验后传入） */
  publicBaseUrl: string
}

export interface SsrRenderResult {
  status: 200 | 404 | 502 | 500
  /** 是否是公开页面；false 表示后台/登录等不应由 SSR 服务的路由 */
  publicRoute: boolean
  html?: string
  headTags?: string
  state?: string
  canonical?: string
  /** 供 Node 服务设置 X-Robots-Tag 的提示（index / noindex） */
  noindex?: boolean
  /** 服务端实际解析出的主题/模式（写入 <html data-ui-theme/data-color-mode> 便于 SSR 首屏无 JS 也正确） */
  theme?: { themeId: string; modeId: string }
}

export async function render(options: SsrRenderOptions): Promise<SsrRenderResult> {
  const publicBaseUrl = options.publicBaseUrl
  const cookieHeader = options.cookieHeader ?? ''
  const head = createHead()
  const themePreference = resolveServerThemePreference(cookieHeader)
  const { app, pinia, router } = createBlogApp({
    mode: 'server',
    hydrate: true,
    head,
    publicBaseUrl,
    themePreference,
  })

  app.use(router)
  await router.push(options.url)
  await router.isReady()
  const route = router.currentRoute.value

  if (route.meta.public !== true) {
    return { status: 404, publicRoute: false }
  }

  const pageData = usePageDataStore(pinia)
  const key = routeDataKey(route)
  const entry = pageData.get(key)

  let status: SsrRenderResult['status'] = 200
  if (route.name === 'not-found' || entry?.status === 'not-found') {
    status = 404
  } else if (entry?.status === 'error') {
    // 上游只读 API 失败/超时：不渲染 200 空壳，由 Node 服务返回 5xx 错误页
    return { status: 502, publicRoute: true }
  }

  const site = useSiteStore(pinia)
  const runtime = useRuntimeStore(pinia)
  const theme = useThemeStore(pinia)
  const siteSnapshot = {
    config: site.config,
    socialLinks: site.socialLinks,
    stats: site.stats,
    loaded: site.loaded,
  }
  const seo = resolveCurrentSeo({
    route: route as never,
    site: { config: site.config, socialLinks: site.socialLinks },
    entries: pageData.entries,
    publicBaseUrl: runtime.publicBaseUrl || publicBaseUrl,
    defaultSiteName: DEFAULT_SITE_NAME,
  })

  const html = await renderToString(app)
  const headPayload = renderSSRHead(head)

  const state: BootstrapState = {
    site: siteSnapshot,
    pageData: pageData.entries,
    runtime: {
      publicBaseUrl: runtime.publicBaseUrl || publicBaseUrl,
      visualSeed: runtime.visualSeed,
      nowIso: runtime.nowIso,
    },
    theme: { themeId: theme.themeId, modeId: theme.modeId },
  }

  return {
    status,
    publicRoute: true,
    html,
    headTags: headPayload.headTags,
    state: serializeBootstrapState(state),
    canonical: seo.canonical,
    noindex: /(^|,)\s*noindex(\s*,|$)/.test(seo.robots),
    theme: { themeId: theme.themeId, modeId: theme.modeId },
  }
}
