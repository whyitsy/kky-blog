#!/usr/bin/env node
/**
 * 公开页 SSR Node 服务（生产 + 本地验证）。
 *
 * 职责：
 *   · 只处理公开页 GET/HEAD：调用 Vite SSR 产出的 entry-server.js 渲染完整 HTML；
 *   · 真实 HTTP 状态：公开路由 200、未知/草稿/已删/旧 GUID 等 404、上游只读 API 失败 502、
 *     渲染异常 500、渲染超时 504（不返回误导性 200 空壳）；
 *   · 规范化重定向：/index.html → 301 /；非根路径尾斜杠 → 301 去斜杠；路径大写字母 → 301 小写；
 *   · 响应头：HTML no-cache + Vary: Cookie（不启用共享 HTML 缓存，避免主题 Cookie 串缓存）、
 *     Link canonical、noindex 页面的 X-Robots-Tag、安全头；
 *   · /healthz 供容器健康检查 / deploy.sh 内部探活（不在 Nginx 公开）；
 *   · 静态 /assets/ 兜底（生产由 Nginx 直接提供，这里只服务本地直连验证）。
 *
 * 安全边界：
 *   · 不渲染 /admin、/me、/login、/auth（直接 404；这些由 Nginx 提供 SPA 并加 noindex 头）；
 *   · 不读取/转发用户 Authorization；主题只从 Cookie 读 blog-ui-theme/blog-ui-mode；
 *   · 不把环境变量/堆栈/内部错误信息输出到 HTML 或日志路径中（日志只输出方法、路径、状态）。
 */
import http from 'node:http'
import { createReadStream, existsSync, readFileSync, statSync } from 'node:fs'
import { dirname, extname, join, resolve, sep } from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'

const __dirname = dirname(fileURLToPath(import.meta.url))
const APP_ROOT = resolve(__dirname, '..')
const CLIENT_DIR = resolve(process.env.SSR_CLIENT_DIR || join(APP_ROOT, 'dist', 'client'))
const SERVER_ENTRY = resolve(process.env.SSR_SERVER_ENTRY || join(APP_ROOT, 'dist', 'server', 'entry-server.js'))
const TEMPLATE_PATH = join(CLIENT_DIR, 'index.html')

const IS_PROD = process.env.NODE_ENV === 'production'
const HOST = process.env.HOST || '0.0.0.0'
const PORT = Number(process.env.PORT) || 3000
const VERSION = process.env.VERSION || 'local'
const GIT_SHA = process.env.GIT_SHA || ''
const BUILD_TIME = process.env.BUILD_TIME || ''
const RENDER_TIMEOUT_MS = positiveNumber(process.env.SSR_RENDER_TIMEOUT_MS, 15_000)
const API_TIMEOUT_MS = positiveNumber(process.env.SSR_API_TIMEOUT_MS, 5_000)

function positiveNumber(raw, fallback) {
  const num = Number(raw)
  return Number.isFinite(num) && num > 0 ? num : fallback
}

function fail(message) {
  console.error(`[ssr] 启动失败：${message}`)
  process.exit(1)
}

/** 规范域名校验：生产必须是 https 且不能是 localhost/回环地址（绝不把 localhost 写进生产 HTML） */
function normalizePublicBaseUrl(raw) {
  const trimmed = (raw ?? '').trim()
  if (!trimmed) return ''
  let url
  try {
    url = new URL(trimmed)
  } catch {
    return ''
  }
  if (url.protocol !== 'http:' && url.protocol !== 'https:') return ''
  if (url.username || url.password) return ''
  if (url.pathname !== '/' && url.pathname !== '') return ''
  if (url.search || url.hash) return ''
  return url.origin
}

function isLoopbackHost(hostname) {
  const host = hostname.toLowerCase().replace(/^\[|\]$/g, '')
  return host === 'localhost' || host === '127.0.0.1' || host === '::1' || host.endsWith('.localhost')
}

const rawBaseUrl = process.env.SITE_PUBLIC_BASE_URL ?? (IS_PROD ? '' : 'http://localhost:3000')
const PUBLIC_BASE_URL = normalizePublicBaseUrl(rawBaseUrl)
if (!PUBLIC_BASE_URL) {
  fail('SITE_PUBLIC_BASE_URL 未配置或非法（应形如 https://www.kkynet.site）')
}
{
  const parsed = new URL(PUBLIC_BASE_URL)
  if (IS_PROD && parsed.protocol !== 'https:') {
    fail('生产环境 SITE_PUBLIC_BASE_URL 必须使用 https')
  }
  if (IS_PROD && isLoopbackHost(parsed.hostname)) {
    fail('生产环境 SITE_PUBLIC_BASE_URL 不能是 localhost/回环地址')
  }
  if (IS_PROD && parsed.hostname.startsWith('www.') === false) {
    console.warn(`[ssr] 提示：SITE_PUBLIC_BASE_URL=${PUBLIC_BASE_URL} 未使用 www. 前缀（按部署配置为准）`)
  }
}

// SSR_API_BASE：生产必填；本地默认指向本机 WebApi（仅开发便捷，不会出现在生产 HTML）
const SSR_API_BASE = (process.env.SSR_API_BASE ?? (IS_PROD ? '' : 'http://127.0.0.1:8080')).trim()
if (!SSR_API_BASE) {
  fail('SSR_API_BASE 未配置（容器内应形如 http://webapi:8080）')
}
try {
  const apiUrl = new URL(SSR_API_BASE)
  if (apiUrl.protocol !== 'http:' && apiUrl.protocol !== 'https:') {
    fail('SSR_API_BASE 必须是 http(s) 绝对地址')
  }
} catch {
  fail('SSR_API_BASE 非法（应为 http://webapi:8080 这样的绝对地址）')
}
// 写回 process.env，供共享的 api/http.ts 服务端分支读取（客户端构建不会包含该值）
process.env.SSR_API_BASE = SSR_API_BASE.replace(/\/+$/, '')
process.env.SSR_API_TIMEOUT_MS = String(API_TIMEOUT_MS)

// ---------------------------------------------------------------- 内部观测上报
// 仅当 SSR_INTERNAL_TOKEN 非空时启用：批量异步上报 RequestMetrics / SeoRouteEvents
// （POST {SSR_API_BASE}/api/internal/...）。上报失败只做节流 warn 或忽略，绝不影响页面响应；
// 不记录 query/原始 slug、不记录 /healthz 与 /api/internal。
const SSR_INTERNAL_TOKEN = (process.env.SSR_INTERNAL_TOKEN ?? '').trim()
const OBSERVABILITY_ENABLED = SSR_INTERNAL_TOKEN.length > 0
const REQUEST_METRICS_URL = `${process.env.SSR_API_BASE}/api/internal/request-metrics`
const SEO_ROUTE_EVENTS_URL = `${process.env.SSR_API_BASE}/api/internal/seo-route-events`
const REPORT_FLUSH_INTERVAL_MS = 4_000
const REPORT_FLUSH_THRESHOLD = 50
const REPORT_BATCH_SIZE = 100
const REPORT_TIMEOUT_MS = 2_000
const REPORT_WARN_INTERVAL_MS = 60_000
const REPORT_SHUTDOWN_BUDGET_MS = 2_000
const BOT_UA_RE = /bot|spider|crawl|slurp|bingpreview|facebookexternalhit|headlesschrome|lighthouse/i
const STATIC_PAGE_ROUTES = new Set(['/', '/posts', '/archive', '/privacy', '/categories', '/tags', '/collections'])
const DETAIL_PAGE_ROUTES = [
  [/^\/post\/[^/]+$/, '/post/{id}'],
  [/^\/categories\/[^/]+$/, '/categories/{id}'],
  [/^\/tags\/[^/]+$/, '/tags/{id}'],
  [/^\/collections\/[^/]+$/, '/collections/{id}'],
]

const pendingMetrics = []
const pendingSeoEvents = []
let reportTimer = null
let reportFlushPromise = null
let lastReportWarnAt = 0
let shuttingDown = false

function isObservabilityPathExcluded(pathname) {
  return pathname === '/healthz' || pathname === '/api/internal' || pathname.startsWith('/api/internal/')
}

function currentBucketStartIso(nowMs) {
  return new Date(Math.floor(nowMs / 3_600_000) * 3_600_000).toISOString()
}

function canonicalizePathForRoute(pathname) {
  let path = pathname
  if (path.length > 1) path = path.replace(/\/+$/, '') || '/'
  path = path.replace(/%[0-9A-Fa-f]{2}|[A-Z]/g, (part) => (part.startsWith('%') ? part : part.toLowerCase()))
  if (path === '/index.html') return '/'
  return path
}

/** 规范化页面分组（不含 query/原始 slug 或 id），用于 RequestMetrics.Route */
function normalizePageRoute(pathname) {
  const path = canonicalizePathForRoute(pathname)
  if (STATIC_PAGE_ROUTES.has(path)) return path
  for (const [pattern, route] of DETAIL_PAGE_ROUTES) {
    if (pattern.test(path)) return route
  }
  if (path.startsWith('/assets/')) return '/assets'
  return '/error'
}

function isBotUserAgent(userAgent) {
  return typeof userAgent === 'string' && BOT_UA_RE.test(userAgent)
}

function readHeaderValue(value) {
  if (typeof value === 'string') return value
  if (Array.isArray(value) && typeof value[0] === 'string') return value[0]
  return ''
}

function warnReportFailure(label, error) {
  const now = Date.now()
  if (now - lastReportWarnAt < REPORT_WARN_INTERVAL_MS) return
  lastReportWarnAt = now
  let reason = '网络异常'
  if (error && error.name === 'TimeoutError') reason = '超时'
  else if (error instanceof Error && error.message) reason = error.message
  console.warn(`[ssr] 内部上报失败（已忽略）：${label}：${reason}`)
}

async function postReport(url, items, label) {
  if (!OBSERVABILITY_ENABLED || items.length === 0) return
  try {
    const response = await fetch(url, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        'X-SSR-Internal-Token': SSR_INTERNAL_TOKEN,
      },
      body: JSON.stringify({ items }),
      signal: AbortSignal.timeout(REPORT_TIMEOUT_MS),
    })
    // 读完响应体避免遗留未消费的流；非 2xx 也只做节流 warn
    await response.arrayBuffer().catch(() => {})
    if (!response.ok) warnReportFailure(label, new Error(`HTTP ${response.status}`))
  } catch (error) {
    warnReportFailure(label, error)
  }
}

function clearReportTimer() {
  if (reportTimer) {
    clearTimeout(reportTimer)
    reportTimer = null
  }
}

function scheduleReportFlush() {
  if (!OBSERVABILITY_ENABLED || shuttingDown || reportTimer) return
  reportTimer = setTimeout(() => {
    reportTimer = null
    void flushReports()
  }, REPORT_FLUSH_INTERVAL_MS)
  // smoke 测试 / 退出场景：定时器不单独撑住事件循环
  if (typeof reportTimer.unref === 'function') reportTimer.unref()
}

function flushReports() {
  if (!OBSERVABILITY_ENABLED) return Promise.resolve()
  if (reportFlushPromise) return reportFlushPromise
  if (pendingMetrics.length === 0 && pendingSeoEvents.length === 0) return Promise.resolve()
  clearReportTimer()
  const metricItems = pendingMetrics.splice(0, REPORT_BATCH_SIZE)
  const seoItems = pendingSeoEvents.splice(0, REPORT_BATCH_SIZE)
  reportFlushPromise = Promise.all([
    postReport(REQUEST_METRICS_URL, metricItems, '请求指标'),
    postReport(SEO_ROUTE_EVENTS_URL, seoItems, 'SEO 路由事件'),
  ])
    .catch(() => {})
    .finally(() => {
      reportFlushPromise = null
      if (!shuttingDown && (pendingMetrics.length > 0 || pendingSeoEvents.length > 0)) {
        scheduleReportFlush()
      }
    })
  return reportFlushPromise
}

function enqueueObservations(metric, seoEvent) {
  if (!OBSERVABILITY_ENABLED) return
  if (metric) pendingMetrics.push(metric)
  if (seoEvent) pendingSeoEvents.push(seoEvent)
  if (pendingMetrics.length + pendingSeoEvents.length >= REPORT_FLUSH_THRESHOLD) {
    void flushReports()
  } else {
    scheduleReportFlush()
  }
}

/**
 * 记录一次 SSR 请求：响应完成（或客户端中断）时产生一条 RequestMetrics；
 * 301/404/410 额外产生一条 SeoRouteEvents（path 去 query/fragment，redirectTo 取 Location）。
 */
function observeRequest(req, res, method, pathname) {
  if (!OBSERVABILITY_ENABLED) return
  const startedAtNs = process.hrtime.bigint()
  const userAgent = readHeaderValue(req.headers['user-agent'])
  const route = normalizePageRoute(pathname)
  let recorded = false
  let redirectLocation = null

  // finish 时响应头已可读不到（getHeader 返回 undefined）：在 writeHead 时捕获 Location
  const originalWriteHead = res.writeHead
  res.writeHead = function (...args) {
    for (const arg of args) {
      if (!arg || typeof arg !== 'object') continue
      const entries = arg instanceof Map ? arg.entries() : Object.entries(arg)
      for (const [key, value] of entries) {
        if (String(key).toLowerCase() === 'location') redirectLocation = readHeaderValue(value)
      }
    }
    if (redirectLocation == null) {
      const existing = res.getHeader('location')
      if (existing != null) redirectLocation = readHeaderValue(existing)
    }
    return originalWriteHead.apply(this, args)
  }

  const finalize = (aborted) => {
    if (recorded) return
    recorded = true
    const nowMs = Date.now()
    const durationMs = Math.max(0, Math.round(Number(process.hrtime.bigint() - startedAtNs) / 1e6))
    const status = aborted ? 499 : res.statusCode || 500
    const isSeoEvent = !aborted && (status === 301 || status === 404 || status === 410)
    enqueueObservations(
      {
        bucketStart: currentBucketStartIso(nowMs),
        route,
        method,
        status,
        count: 1,
        totalDurationMs: durationMs,
        maxDurationMs: durationMs,
      },
      isSeoEvent
        ? {
            occurredAt: new Date(nowMs).toISOString(),
            path: pathname,
            status,
            redirectTo: status === 301 ? redirectLocation || null : null,
            isBot: isBotUserAgent(userAgent),
          }
        : null,
    )
  }

  res.once('finish', () => finalize(false))
  res.once('close', () => {
    if (!res.writableFinished) finalize(true)
  })
}

async function flushReportsBeforeExit() {
  if (!OBSERVABILITY_ENABLED) return
  const deadline = Date.now() + REPORT_SHUTDOWN_BUDGET_MS
  try {
    while (Date.now() < deadline && (reportFlushPromise || pendingMetrics.length > 0 || pendingSeoEvents.length > 0)) {
      if (reportFlushPromise) {
        await Promise.race([
          reportFlushPromise,
          new Promise((resolve) => setTimeout(resolve, Math.max(1, deadline - Date.now()))),
        ])
      } else {
        await flushReports()
      }
    }
  } catch {
    /* 退出前上报失败忽略 */
  }
  clearReportTimer()
}

if (!existsSync(TEMPLATE_PATH)) fail(`缺少客户端模板：${TEMPLATE_PATH}（先执行 npm run build:ssr）`)
if (!existsSync(SERVER_ENTRY)) fail(`缺少 SSR 入口：${SERVER_ENTRY}（先执行 npm run build:ssr）`)

const template = readFileSync(TEMPLATE_PATH, 'utf8')
let renderPage
try {
  const entry = await import(pathToFileURL(SERVER_ENTRY).href)
  renderPage = entry.render
} catch (error) {
  fail(`加载 SSR 入口失败：${error instanceof Error ? error.message : String(error)}`)
}
if (typeof renderPage !== 'function') fail('SSR 入口缺少 render 导出')

const PRIVATE_PREFIXES = ['/admin', '/me', '/login', '/auth']
const THEME_ID_RE = /^[a-z0-9-]{1,40}$/

function isPrivatePath(pathname) {
  return PRIVATE_PREFIXES.some(
    (prefix) => pathname === prefix || pathname.startsWith(`${prefix}/`),
  )
}

const CONTENT_TYPES = {
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.jpeg': 'image/jpeg',
  '.webp': 'image/webp',
  '.gif': 'image/gif',
  '.ico': 'image/x-icon',
  '.woff': 'font/woff',
  '.woff2': 'font/woff2',
  '.ttf': 'font/ttf',
  '.json': 'application/json; charset=utf-8',
  '.map': 'application/json; charset=utf-8',
}

const SECURITY_HEADERS = {
  'X-Content-Type-Options': 'nosniff',
  'X-Frame-Options': 'SAMEORIGIN',
  'Referrer-Policy': 'strict-origin-when-cross-origin',
}

function escapeHtml(value) {
  return String(value)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
}

function send(res, status, headers, body, method) {
  const payload = body === undefined ? '' : body
  const length = Buffer.byteLength(payload)
  res.writeHead(status, { ...SECURITY_HEADERS, ...headers, 'Content-Length': length })
  if (method === 'HEAD') res.end()
  else res.end(payload)
}

function sendJson(res, status, payload, method) {
  send(res, status, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store' }, JSON.stringify(payload), method)
}

function sendText(res, status, text, method, extra = {}) {
  send(res, status, { 'Content-Type': 'text/plain; charset=utf-8', 'Cache-Control': 'no-store', ...extra }, text, method)
}

function sendRedirect(res, location, method) {
  send(res, 301, { Location: location, 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'public, max-age=300' }, '<!doctype html><title>Moved</title>', method)
}

/** 极简错误页（不依赖主题/站点数据，绝不包含内部错误信息） */
function renderErrorHtml(status, title, message) {
  return `<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="robots" content="noindex">
<title>${escapeHtml(title)}</title>
<style>
html,body{margin:0;height:100%}body{display:flex;align-items:center;justify-content:center;background:#111318;color:#e8ecf4;font-family:system-ui,-apple-system,"Segoe UI",sans-serif}
main{max-width:560px;padding:32px;text-align:center}h1{font-size:56px;margin:0 0 12px}p{color:#9aa4b5;line-height:1.8;margin:0 0 24px}a{color:#22c5dc}
</style>
</head>
<body><main><h1>${escapeHtml(String(status))}</h1><h2>${escapeHtml(title)}</h2><p>${escapeHtml(message)}</p><a href="/">返回首页</a></main></body>
</html>`
}

const ERROR_PAGES = {
  404: { title: '页面不存在', message: '找不到了，它可能已被删除，或者链接拼写有误。' },
  500: { title: '服务暂时不可用', message: '服务开小差了，请稍后重试。' },
  502: { title: '服务暂时不可用', message: '页面暂时无法加载，请稍后重试。' },
  504: { title: '页面加载超时', message: '服务响应过慢，请稍后重试。' },
}

function sendErrorPage(res, status, method, extraHeaders = {}) {
  const page = ERROR_PAGES[status] ?? ERROR_PAGES[500]
  const html = renderErrorHtml(status, page.title, page.message)
  send(
    res,
    status,
    {
      'Content-Type': 'text/html; charset=utf-8',
      'Cache-Control': 'no-store',
      'X-Robots-Tag': 'noindex',
      ...extraHeaders,
    },
    html,
    method,
  )
}

/** 将 SSR 结果注入构建期模板（函数式替换，避免内容里的 $& 等被 String.replace 解释） */
function assembleHtml(result) {
  let html = template
  const headTags = result.headTags ?? ''
  // head 管理器已输出唯一 <title> 时，移除模板里的静态兜底 title，避免重复
  if (/<title[\s>]/i.test(headTags)) {
    html = html.replace(/<title[^>]*>[\s\S]*?<\/title>\s*/i, '')
  }
  html = html.replace('<!--app-head-->', () => headTags)

  const theme = result.theme
  if (theme && THEME_ID_RE.test(theme.themeId) && THEME_ID_RE.test(theme.modeId)) {
    html = html.replace(/<html\b([^>]*)>/i, (_match, attrs) => {
      const cleaned = String(attrs)
        .replace(/\sdata-ui-theme="[^"]*"/gi, '')
        .replace(/\sdata-color-mode="[^"]*"/gi, '')
      return `<html${cleaned} data-ui-theme="${theme.themeId}" data-color-mode="${theme.modeId}">`
    })
  }

  html = html.replace('<!--app-html-->', () => result.html ?? '')
  if (result.state) {
    html = html.replace(
      '<!--app-state-->',
      () => `<script>window.__BLOG_SSR__=${result.state};</script>`,
    )
  } else {
    html = html.replace('<!--app-state-->', '')
  }
  return html
}

/** 公开静态资源（/assets/）兜底；生产环境 Nginx 在前面直接返回，不会到 SSR */
function tryServeAsset(req, res, pathname, method) {
  if (!pathname.startsWith('/assets/')) return false
  let relative
  try {
    relative = decodeURIComponent(pathname.slice('/assets/'.length))
  } catch {
    sendErrorPage(res, 404, method)
    return true
  }
  if (!relative || relative.includes('\0')) {
    sendErrorPage(res, 404, method)
    return true
  }
  const segments = relative.split('/')
  if (segments.some((segment) => segment === '' || segment === '.' || segment === '..')) {
    sendErrorPage(res, 404, method)
    return true
  }
  const assetsRoot = resolve(CLIENT_DIR, 'assets')
  const filePath = resolve(assetsRoot, ...segments)
  if (filePath !== assetsRoot && !filePath.startsWith(assetsRoot + sep)) {
    sendErrorPage(res, 404, method)
    return true
  }
  let stat
  try {
    stat = statSync(filePath)
  } catch {
    sendErrorPage(res, 404, method)
    return true
  }
  if (!stat.isFile()) {
    sendErrorPage(res, 404, method)
    return true
  }
  const headers = {
    'Content-Type': CONTENT_TYPES[extname(filePath).toLowerCase()] ?? 'application/octet-stream',
    'Content-Length': stat.size,
    'Cache-Control': 'public, max-age=31536000, immutable',
    ...SECURITY_HEADERS,
  }
  res.writeHead(200, headers)
  if (method === 'HEAD') {
    res.end()
    return true
  }
  createReadStream(filePath).pipe(res)
  return true
}

function withTimeout(promise, ms) {
  let timer
  const timeout = new Promise((_, reject) => {
    timer = setTimeout(() => {
      const error = new Error('ssr-render-timeout')
      error.code = 'SSR_TIMEOUT'
      reject(error)
    }, ms)
  })
  return Promise.race([promise, timeout]).finally(() => clearTimeout(timer))
}

const server = http.createServer(async (req, res) => {
  const method = (req.method || 'GET').toUpperCase()
  let url
  try {
    url = new URL(req.url || '/', 'http://ssr.internal')
  } catch {
    const rawPath = (req.url || '/').split(/[?#]/, 1)[0] || '/'
    observeRequest(req, res, method, rawPath.startsWith('/') ? rawPath : '/error')
    sendErrorPage(res, 404, method)
    return
  }
  const pathname = url.pathname
  const search = url.search
  if (!isObservabilityPathExcluded(pathname)) observeRequest(req, res, method, pathname)

  // /healthz 仅内部健康检查（不对外经 Nginx 公开）
  if (pathname === '/healthz') {
    if (method !== 'GET' && method !== 'HEAD') {
      sendText(res, 405, 'Method Not Allowed', method, { Allow: 'GET, HEAD' })
      return
    }
    sendJson(res, 200, {
      status: 'ok',
      version: VERSION,
      gitSha: GIT_SHA,
      buildTime: BUILD_TIME,
      uptimeSec: Math.round(process.uptime()),
    }, method)
    return
  }

  if (method !== 'GET' && method !== 'HEAD') {
    sendText(res, 405, 'Method Not Allowed', method, { Allow: 'GET, HEAD' })
    return
  }

  // 后台/登录/作者区由 Nginx 提供 SPA，SSR 不服务这些路由（直接 404，避免登录态/复杂化）
  if (isPrivatePath(pathname)) {
    sendErrorPage(res, 404, method)
    return
  }

  // 规范化：去尾斜杠、路径小写（保留 %XX 编码大小写）、/index.html → /
  let canonicalPath = pathname
  if (canonicalPath.length > 1) canonicalPath = canonicalPath.replace(/\/+$/, '') || '/'
  canonicalPath = canonicalPath.replace(/%[0-9A-Fa-f]{2}|[A-Z]/g, (part) =>
    part.startsWith('%') ? part : part.toLowerCase(),
  )
  if (canonicalPath === '/index.html') {
    sendRedirect(res, '/', method)
    return
  }
  if (canonicalPath !== pathname) {
    sendRedirect(res, `${canonicalPath}${search}`, method)
    return
  }

  if (tryServeAsset(req, res, pathname, method)) return

  const cookieHeader = typeof req.headers.cookie === 'string' ? req.headers.cookie : ''
  let result
  try {
    result = await withTimeout(
      renderPage({
        url: `${pathname}${search}`,
        cookieHeader,
        publicBaseUrl: PUBLIC_BASE_URL,
      }),
      RENDER_TIMEOUT_MS,
    )
  } catch (error) {
    if (error && error.code === 'SSR_TIMEOUT') {
      console.error(`[ssr] 504 ${method} ${pathname}（渲染超过 ${RENDER_TIMEOUT_MS}ms）`)
      sendErrorPage(res, 504, method, { 'Retry-After': '5' })
      return
    }
    console.error(`[ssr] 500 ${method} ${pathname}（渲染异常：${error instanceof Error ? error.message : 'unknown'}）`)
    sendErrorPage(res, 500, method)
    return
  }

  if (!result || result.publicRoute === false) {
    sendErrorPage(res, 404, method)
    return
  }
  if (result.status === 502) {
    console.error(`[ssr] 502 ${method} ${pathname}（上游公开只读 API 失败/超时）`)
    sendErrorPage(res, 502, method, { 'Retry-After': '5' })
    return
  }
  if (result.status !== 200 && result.status !== 404) {
    console.error(`[ssr] ${result.status} ${method} ${pathname}`)
    sendErrorPage(res, result.status >= 500 ? result.status : 500, method)
    return
  }

  let html
  try {
    html = assembleHtml(result)
  } catch (error) {
    console.error(`[ssr] 500 ${method} ${pathname}（模板注入失败：${error instanceof Error ? error.message : 'unknown'}）`)
    sendErrorPage(res, 500, method)
    return
  }

  const headers = {
    'Content-Type': 'text/html; charset=utf-8',
    // 主题 Cookie 参与 SSR：不做共享缓存；Vary: Cookie 仅作提示，不依赖它做共享缓存
    'Cache-Control': 'no-cache',
    Vary: 'Cookie',
  }
  if (result.canonical) {
    headers.Link = `<${result.canonical}>; rel="canonical"`
  }
  if (result.noindex) {
    headers['X-Robots-Tag'] = 'noindex'
  }
  send(res, result.status, headers, html, method)
})

server.headersTimeout = 20_000
server.requestTimeout = 30_000
server.keepAliveTimeout = 65_000

server.on('clientError', (_error, socket) => {
  if (socket.writable) socket.end('HTTP/1.1 400 Bad Request\r\n\r\n')
})

server.listen(PORT, HOST, () => {
  console.log(
    `[ssr] listening on http://${HOST}:${PORT} (env=${IS_PROD ? 'production' : 'development'}, base=${PUBLIC_BASE_URL}, version=${VERSION}${GIT_SHA ? `, sha=${GIT_SHA.slice(0, 7)}` : ''})`,
  )
})

function shutdown(signal) {
  if (shuttingDown) return
  shuttingDown = true
  clearReportTimer()
  console.log(`[ssr] 收到 ${signal}，停止接收新请求…`)
  server.close(() => {
    void flushReportsBeforeExit().finally(() => process.exit(0))
  })
  setTimeout(() => process.exit(0), 8000).unref()
}
process.on('SIGTERM', () => shutdown('SIGTERM'))
process.on('SIGINT', () => shutdown('SIGINT'))
process.on('unhandledRejection', (reason) => {
  console.error('[ssr] unhandledRejection：', reason instanceof Error ? reason.message : 'unknown')
})
