#!/usr/bin/env node
/**
 * SSR 冒烟测试（无外部依赖，CI 前端 job 与本地均可跑）：
 *   1. 起一个 mock 只读公开 API（仅供 SSR 内部调用，随机端口）；
 *   2. 起构建后的 SSR Node 服务（NODE_ENV=production + https 规范域名 + 测试内部令牌）；
 *   3. 请求首页/文章/搜索/分类/标签/归档/专栏/隐私/404/旧 GUID/旧筛选/规范化 301/5xx 等，
 *      断言状态码、head（title/meta/canonical/robots/OG/JSON-LD）、主题 Cookie SSR、净化后的正文、
 *      以及「SSR 从不调用计数接口/埋点接口、不转发用户 Authorization、携带内部令牌头」。
 *
 * 运行：npm run build:ssr && npm run test:ssr
 */
import assert from 'node:assert/strict'
import http from 'node:http'
import { spawn } from 'node:child_process'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const __dirname = dirname(fileURLToPath(import.meta.url))
const FRONTEND_ROOT = resolve(__dirname, '..')
const INTERNAL_TOKEN = 'smoke-internal-token-do-not-use-in-production'

// ---------------------------------------------------------------- mock API

const guid = '11111111-1111-1111-1111-111111111111'
const postDto = {
  id: '22222222-2222-2222-2222-222222222222',
  title: 'Smoke Post 原始标题',
  slug: 'smoke-post',
  content: [
    '## 第一节：标题',
    '',
    '正文包含 **粗体** 与 `inline code`。',
    '',
    '```js',
    'const answer = 42',
    '```',
    '',
    '$$x^2 + y^2$$',
    '',
    '<script>alert("xss")</script>',
    '<img src="x" onerror="alert(1)">',
    '<font style="color: red">font unwrap</font>',
    '',
    '[坏链接](javascript:alert(1))',
    '',
    '## 第二节',
    '',
    '结尾。',
  ].join('\n'),
  summary: '用于 SSR 冒烟测试的文章摘要。',
  coverImage: '/api/files/cover.png',
  categoryId: 'cat-1',
  categoryName: '分类A',
  categorySlug: 'smoke-category',
  tags: [{ id: 'tag-1', name: '标签A', slug: 'smoke-tag', postCount: 2, version: 1 }],
  collections: [{ id: 'col-1', title: '专栏A', slug: 'smoke-column' }],
  authorId: 'author-1',
  authorName: '测试作者',
  authorAvatar: '/api/files/avatar.png',
  createdByUserId: 'user-1',
  publishedAt: '2026-12-01T08:00:00+08:00',
  updatedAt: '2026-12-20T10:00:00+08:00',
  viewCount: 42,
  wordCount: 800,
  version: 1,
}

const listItem = {
  id: postDto.id,
  title: postDto.title,
  slug: postDto.slug,
  summary: '列表摘要',
  coverImage: postDto.coverImage,
  categoryId: postDto.categoryId,
  categoryName: postDto.categoryName,
  categorySlug: postDto.categorySlug,
  tags: postDto.tags,
  collections: [],
  publishedAt: postDto.publishedAt,
  viewCount: 42,
}

function paged(items, page = 1, pageSize = 12, total = items.length) {
  return { items, total, page, pageSize, totalPages: Math.max(1, Math.ceil(total / pageSize)) }
}

// 专栏分页 mock 数据：total=13 让第一页（12）与第二页（1）内容不同，便于验证 SSR 按页渲染
const collectionDto = {
  id: 'col-1',
  title: '专栏A',
  slug: 'smoke-column',
  description: '专栏描述',
  coverImage: '/api/files/col-cover.png',
  sortOrder: 1,
  isPublished: true,
  postCount: 13,
  version: 1,
}
const secondCollectionDto = {
  id: 'col-2',
  title: '专栏B',
  slug: 'second-column',
  description: '第二页专栏',
  coverImage: '',
  sortOrder: 2,
  isPublished: true,
  postCount: 0,
  version: 1,
}
const collectionPostItem = {
  id: postDto.id,
  title: postDto.title,
  slug: postDto.slug,
  summary: '列表摘要',
  coverImage: postDto.coverImage,
  publishedAt: postDto.publishedAt,
  viewCount: 42,
  sortOrder: 1,
}
const collectionSecondPageItem = {
  id: '33333333-3333-3333-3333-333333333333',
  title: '第二页文章',
  slug: 'page-two-post',
  summary: '第二页摘要',
  coverImage: '',
  publishedAt: '2026-11-15T08:00:00+08:00',
  viewCount: 1,
  sortOrder: 13,
}
// 可变总数：前面的多页断言用 13，后面的单页断言临时改成 1 或 2
let collectionsTotal = 13
let collectionPostsTotal = 13
// 归档第二页（更早的月份组）条目：SSR 首屏不应包含它
const archiveSecondPageItem = {
  id: collectionSecondPageItem.id,
  title: '更早的归档文章',
  slug: 'older-archive-post',
  publishedAt: collectionSecondPageItem.publishedAt,
}

const siteConfig = {
  siteName: 'Smoke Blog',
  logoName: 'S',
  siteLogo: null,
  heroSubtitles: ['烟雾测试副标题'],
  heroBackgrounds: ['/api/files/hero1.png', '/api/files/hero2.png', '/api/files/hero3.png'],
  contentBackgrounds: ['/api/files/bg1.png', '/api/files/bg2.png'],
  foundingDate: '2024-01-01T00:00:00+08:00',
  siteDescription: '用于 SSR 冒烟测试的站点描述。',
  siteDefaultOgImage: '/api/files/default-og.png',
  siteVerificationGoogle: 'google-verify-token',
  siteVerificationBing: 'bing-verify-token',
  siteVerificationBaidu: 'baidu-verify-token',
  versions: {},
}

const apiRequests = []

function json(res, status, payload, delayMs = 0) {
  setTimeout(() => {
    const body = JSON.stringify(payload)
    res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8' })
    res.end(body)
  }, delayMs)
}

const ok = (res, data, delay = 0) => json(res, 200, { code: 0, message: 'ok', data }, delay)
const notFound = (res, message = '资源不存在') =>
  json(res, 200, { code: 4040, message, data: null })

const mockApi = http.createServer((req, res) => {
  const url = new URL(req.url || '/', 'http://mock.local')
  const path = url.pathname
  apiRequests.push({
    method: req.method,
    path,
    query: Object.fromEntries(url.searchParams.entries()),
    authorization: req.headers.authorization,
    internalToken: req.headers['x-ssr-internal-token'],
  })

  // SSR 内部指标/SEO 上报（异步、可丢弃）：mock 返回成功，行为与生产内部接口一致
  if (path === '/api/internal/request-metrics' || path === '/api/internal/seo-route-events') {
    json(res, 200, { code: 0 })
    return
  }

  // 计数/埋点接口绝不能被 SSR 调用（记录后返回 500，测试会检查记录）
  if (path.startsWith('/api/analytics/')) {
    json(res, 500, { code: 5000, message: 'SSR must not call analytics', data: null })
    return
  }
  if (/^\/api\/posts\/[0-9a-f-]{36}$/i.test(path)) {
    json(res, 500, { code: 5000, message: 'SSR must not call counting post detail', data: null })
    return
  }

  if (path === '/api/site/config') return ok(res, siteConfig)
  if (path === '/api/site/social-links') {
    return ok(res, [
      { id: 's1', name: 'GitHub', icon: 'github', url: 'https://github.com/example', sortOrder: 1, isVisible: true, version: 1 },
      { id: 's2', name: '隐藏', icon: 'rss', url: 'https://hidden.example', sortOrder: 2, isVisible: false, version: 1 },
    ])
  }
  if (path === '/api/site/stats') {
    return ok(res, { siteDays: 100, totalPosts: 2, totalWords: 1000, totalViews: 123, tagCount: 2, categoryCount: 2 })
  }

  if (path === '/api/posts/search') {
    if (url.searchParams.get('keyword') === 'boom') {
      json(res, 500, { code: 5000, message: 'mock upstream exploded', data: null })
      return
    }
    return ok(res, paged([listItem], Number(url.searchParams.get('page')) || 1, 12, 1))
  }
  if (path === '/api/posts/archives/paged') {
    const page = Number(url.searchParams.get('page')) || 1
    const pageSize = Number(url.searchParams.get('pageSize')) || 6
    return ok(res, {
      totalPosts: 2,
      totalGroups: 2,
      page,
      pageSize,
      hasMore: page < 2,
      groups:
        page >= 2
          ? [
              {
                year: 2026,
                month: 11,
                items: [archiveSecondPageItem],
              },
            ]
          : [
              {
                year: 2026,
                month: 12,
                items: [
                  {
                    id: postDto.id,
                    title: postDto.title,
                    slug: postDto.slug,
                    publishedAt: postDto.publishedAt,
                  },
                ],
              },
            ],
    })
  }
  if (path === '/api/posts/archives') {
    return ok(res, [
      {
        year: 2026,
        month: 12,
        items: [{ id: postDto.id, title: postDto.title, slug: postDto.slug, publishedAt: postDto.publishedAt }],
      },
    ])
  }
  if (path === '/api/posts') {
    const categoryId = url.searchParams.get('categoryId')
    const tagId = url.searchParams.get('tagId')
    if (categoryId === 'cat-empty' || tagId === 'tag-empty') {
      return ok(res, paged([], Number(url.searchParams.get('page')) || 1, 12, 0))
    }
    return ok(res, paged([listItem], Number(url.searchParams.get('page')) || 1, 12, 1))
  }
  if (path === '/api/posts/by-slug/smoke-post') return ok(res, postDto)
  if (path.startsWith('/api/posts/by-slug/')) return notFound(res, '文章不存在')

  if (path === '/api/categories') {
    return ok(res, [
      { id: 'cat-1', name: '分类A', slug: 'smoke-category', postCount: 2, version: 1 },
      { id: 'cat-empty', name: '空分类', slug: 'empty-category', postCount: 0, version: 1 },
    ])
  }
  if (path === '/api/categories/by-slug/smoke-category') {
    return ok(res, { id: 'cat-1', name: '分类A', slug: 'smoke-category', postCount: 2, version: 1 })
  }
  if (path === '/api/categories/by-slug/empty-category') {
    return ok(res, { id: 'cat-empty', name: '空分类', slug: 'empty-category', postCount: 0, version: 1 })
  }
  if (path.startsWith('/api/categories/by-slug/')) return notFound(res, '分类不存在')

  if (path === '/api/tags') {
    return ok(res, [
      { id: 'tag-1', name: '标签A', slug: 'smoke-tag', postCount: 2, version: 1 },
      { id: 'tag-empty', name: '空标签', slug: 'empty-tag', postCount: 0, version: 1 },
    ])
  }
  if (path === '/api/tags/by-slug/smoke-tag') {
    return ok(res, { id: 'tag-1', name: '标签A', slug: 'smoke-tag', postCount: 2, version: 1 })
  }
  if (path === '/api/tags/by-slug/empty-tag') {
    return ok(res, { id: 'tag-empty', name: '空标签', slug: 'empty-tag', postCount: 0, version: 1 })
  }
  if (path.startsWith('/api/tags/by-slug/')) return notFound(res, '标签不存在')

  if (path === '/api/collections/paged') {
    const page = Number(url.searchParams.get('page')) || 1
    const pageSize = Number(url.searchParams.get('pageSize')) || 12
    if (pageSize === 3) {
      // 首页侧栏：只取前 3 个已发布专栏
      return ok(res, paged([collectionDto, secondCollectionDto], 1, pageSize, 2))
    }
    const items =
      collectionsTotal <= pageSize
        ? [collectionDto, secondCollectionDto].slice(0, collectionsTotal)
        : page >= 2
          ? [secondCollectionDto]
          : [collectionDto]
    return ok(res, paged(items, page, pageSize, collectionsTotal))
  }
  const pagedCollectionMatch = path.match(/^\/api\/collections\/([^/]+)\/paged$/)
  if (pagedCollectionMatch) {
    const slug = decodeURIComponent(pagedCollectionMatch[1])
    if (slug !== 'smoke-column') return notFound(res, '专栏不存在')
    const page = Number(url.searchParams.get('page')) || 1
    const pageSize = Number(url.searchParams.get('pageSize')) || 12
    const items =
      collectionPostsTotal <= pageSize
        ? [collectionPostItem]
        : page >= 2
          ? [collectionSecondPageItem]
          : [collectionPostItem]
    return ok(res, {
      collection: { ...collectionDto, postCount: collectionPostsTotal },
      posts: paged(items, page, pageSize, collectionPostsTotal),
    })
  }
  if (path === '/api/collections') {
    return ok(res, [
      {
        id: 'col-1',
        title: '专栏A',
        slug: 'smoke-column',
        description: '专栏描述',
        coverImage: '/api/files/col-cover.png',
        sortOrder: 1,
        isPublished: true,
        postCount: 1,
        version: 1,
      },
    ])
  }
  if (path === '/api/collections/smoke-column') {
    return ok(res, {
      id: 'col-1',
      title: '专栏A',
      slug: 'smoke-column',
      description: '专栏描述',
      coverImage: '/api/files/col-cover.png',
      sortOrder: 1,
      isPublished: true,
      postCount: 1,
      version: 1,
      posts: [
        {
          id: postDto.id,
          title: postDto.title,
          slug: postDto.slug,
          summary: '列表摘要',
          coverImage: postDto.coverImage,
          publishedAt: postDto.publishedAt,
          viewCount: 42,
          sortOrder: 1,
        },
      ],
    })
  }
  if (path.startsWith('/api/collections/')) return notFound(res, '专栏不存在')

  json(res, 404, { code: 4040, message: 'not found', data: null })
})

// 冒烟里同一连接池会复用 keep-alive socket；把 mock 的空闲超时调大，避免测试自身的连接关闭竞态
mockApi.keepAliveTimeout = 120_000
mockApi.headersTimeout = 130_000

// ---------------------------------------------------------------- helpers

function listen(server) {
  return new Promise((resolvePort, reject) => {
    server.once('error', reject)
    server.listen(0, '127.0.0.1', () => resolvePort(server.address().port))
  })
}

async function getFreePort() {
  const probe = http.createServer()
  const port = await listen(probe)
  await new Promise((r) => probe.close(r))
  return port
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

async function waitFor(url, timeoutMs = 20000) {
  const started = Date.now()
  while (Date.now() - started < timeoutMs) {
    try {
      const res = await fetch(url)
      if (res.ok) return
    } catch {
      /* not up yet */
    }
    await sleep(150)
  }
  throw new Error(`等待 ${url} 超时`)
}

let passed = 0
function check(name, fn) {
  try {
    fn()
    passed += 1
    console.log(`  ✓ ${name}`)
  } catch (error) {
    console.error(`  ✗ ${name}`)
    throw error
  }
}

function request(base, path, options = {}) {
  return fetch(`${base}${path}`, { redirect: 'manual', ...options })
}

function metaContent(html, attr, value) {
  const tag = html.match(new RegExp(`<meta[^>]*${attr}="${value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}"[^>]*>`, 'i'))
  if (!tag) return null
  const content = tag[0].match(/content="([^"]*)"/i)
  return content ? content[1] : null
}

function linkHref(html, rel) {
  const tag = html.match(new RegExp(`<link[^>]*rel="${rel}"[^>]*>`, 'i'))
  if (!tag) return null
  const href = tag[0].match(/href="([^"]*)"/i)
  return href ? href[1] : null
}

function jsonLdBlocks(html) {
  const blocks = []
  const re = /<script[^>]*type="application\/ld\+json"[^>]*>([\s\S]*?)<\/script>/gi
  let match
  while ((match = re.exec(html))) {
    blocks.push(JSON.parse(match[1]))
  }
  return blocks
}

function assertNoSearchAction(html) {
  assert.ok(!/SearchAction/i.test(html), '不应输出 SearchAction')
}

// ---------------------------------------------------------------- main

let ssrProcess
let exitCode = 0
let ssrLogs = []

try {
  const mockPort = await listen(mockApi)
  const ssrPort = await getFreePort()
  const ssrBase = `http://127.0.0.1:${ssrPort}`

  ssrProcess = spawn(process.execPath, [resolve(FRONTEND_ROOT, 'server/index.mjs')], {
    cwd: FRONTEND_ROOT,
    env: {
      ...process.env,
      NODE_ENV: 'production',
      HOST: '127.0.0.1',
      PORT: String(ssrPort),
      SSR_API_BASE: `http://127.0.0.1:${mockPort}`,
      SITE_PUBLIC_BASE_URL: 'https://www.kkynet.site',
      SSR_INTERNAL_TOKEN: INTERNAL_TOKEN,
      SSR_RENDER_TIMEOUT_MS: '8000',
      SSR_API_TIMEOUT_MS: '3000',
      VERSION: 'smoke',
      GIT_SHA: 'deadbeefdeadbeef',
      BUILD_TIME: '2026-12-28T00:00:00Z',
    },
    stdio: ['ignore', 'pipe', 'pipe'],
  })
  ssrLogs = []
  ssrProcess.stdout.on('data', (chunk) => ssrLogs.push(chunk.toString()))
  ssrProcess.stderr.on('data', (chunk) => ssrLogs.push(chunk.toString()))

  try {
    await waitFor(`${ssrBase}/healthz`)
  } catch (error) {
    console.error('SSR 服务未启动，日志：\n' + ssrLogs.join(''))
    throw error
  }

  console.log('\n[1] 首页 / 主题 Cookie / head / JSON-LD')
  {
    const res = await request(ssrBase, '/')
    const html = await res.text()
    check('首页 200 + text/html + no-cache + Vary Cookie', () => {
      assert.equal(res.status, 200)
      assert.match(res.headers.get('content-type') || '', /^text\/html; charset=utf-8/i)
      assert.equal(res.headers.get('cache-control'), 'no-cache')
      assert.match(res.headers.get('vary') || '', /Cookie/i)
    })
    check('首页默认主题属性/aurora 外壳', () => {
      assert.match(html, /<html[^>]*data-ui-theme="aurora"[^>]*data-color-mode="dark"/)
      assert.match(html, /class="shell"/)
    })
    check('首页 title/description/canonical/robots/OG', () => {
      assert.match(html, /<title>Smoke Blog<\/title>/)
      assert.equal(metaContent(html, 'name', 'description'), '用于 SSR 冒烟测试的站点描述。')
      assert.equal(metaContent(html, 'name', 'robots'), 'index,follow')
      assert.equal(linkHref(html, 'canonical'), 'https://www.kkynet.site/')
      assert.equal(metaContent(html, 'property', 'og:type'), 'website')
      assert.equal(metaContent(html, 'property', 'og:site_name'), 'Smoke Blog')
      assert.equal(metaContent(html, 'property', 'og:image'), 'https://www.kkynet.site/api/files/default-og.png')
      assert.equal(metaContent(html, 'name', 'twitter:card'), 'summary_large_image')
      assert.equal(metaContent(html, 'name', 'google-site-verification'), 'google-verify-token')
      assert.equal(metaContent(html, 'name', 'msvalidate.01'), 'bing-verify-token')
      assert.equal(metaContent(html, 'name', 'baidu-site-verification'), 'baidu-verify-token')
    })
    check('首页 WebSite + Person JSON-LD 且无 SearchAction', () => {
      const blocks = jsonLdBlocks(html)
      const types = blocks.map((b) => b['@type'])
      assert.ok(types.includes('WebSite'))
      assert.ok(types.includes('Person'))
      const website = blocks.find((b) => b['@type'] === 'WebSite')
      assert.equal(website.url, 'https://www.kkynet.site/')
      assert.equal(website.inLanguage, 'zh-CN')
      assert.ok(!website.potentialAction)
      assertNoSearchAction(html)
    })
    check('首页 SSR 正文包含文章内容（非空壳）', () => {
      assert.ok(html.includes('Smoke Post 原始标题'))
      assert.ok(html.includes('最新文章'))
      assert.ok(html.includes('分类A'))
      assert.ok(html.includes('专栏A'))
    })
    check('首页注入首屏状态且脚本安全转义', () => {
      assert.match(html, /<script>window\.__BLOG_SSR__=\{/)
      assert.ok(!html.includes('</script><script>'))
    })
    check('首页不包含 Analytics 采集调用', () => {
      assert.ok(!apiRequests.some((r) => r.path.startsWith('/api/analytics')))
    })
  }

  console.log('\n[2] 主题 Cookie SSR（paper/ink、aurora/light、非法值回退）')
  {
    const res = await request(ssrBase, '/', {
      headers: { Cookie: 'blog-ui-theme=paper; blog-ui-mode=ink' },
    })
    const html = await res.text()
    check('Cookie 主题在服务端按 paper/ink 渲染（主题外壳与模式一致）', () => {
      assert.equal(res.status, 200)
      assert.match(html, /<html[^>]*data-ui-theme="paper"[^>]*data-color-mode="ink"/)
      assert.match(html, /class="pp-shell"/)
      assert.ok(!html.includes('class="shell"'))
      assert.match(html, /"themeId":"paper"/)
      assert.match(html, /"modeId":"ink"/)
      assert.ok(html.includes('2026 年'), '墨纸头版日期由 SSR 渲染')
      assert.ok(html.includes('纸白版'), '墨纸版次显示纸白')
    })
    const light = await request(ssrBase, '/', {
      headers: { Cookie: 'blog-ui-theme=aurora; blog-ui-mode=light' },
    })
    const lightHtml = await light.text()
    check('Cookie 主题 aurora/light 服务端渲染正确', () => {
      assert.equal(light.status, 200)
      assert.match(lightHtml, /<html[^>]*data-ui-theme="aurora"[^>]*data-color-mode="light"/)
      assert.match(lightHtml, /class="shell"/)
      assert.match(lightHtml, /"modeId":"light"/)
    })
    const bad = await request(ssrBase, '/', { headers: { Cookie: 'blog-ui-theme=evil-theme' } })
    const badHtml = await bad.text()
    check('非法主题回退 aurora 默认', () => {
      assert.equal(bad.status, 200)
      assert.match(badHtml, /<html[^>]*data-ui-theme="aurora"/)
      assert.ok(!badHtml.includes('evil-theme'))
    })
  }

  console.log('\n[3] 文章详情（by-slug、净化、JSON-LD、OG）')
  {
    const res = await request(ssrBase, '/post/smoke-post')
    const html = await res.text()
    check('文章 200', () => assert.equal(res.status, 200))
    check('文章标题使用文章标题 + 站点名，描述使用摘要', () => {
      assert.match(html, /<title>Smoke Post 原始标题 - Smoke Blog<\/title>/)
      assert.equal(metaContent(html, 'name', 'description'), '用于 SSR 冒烟测试的文章摘要。')
    })
    check('文章 canonical/robots/OG article', () => {
      assert.equal(linkHref(html, 'canonical'), 'https://www.kkynet.site/post/smoke-post')
      assert.equal(res.headers.get('link'), '<https://www.kkynet.site/post/smoke-post>; rel="canonical"')
      assert.equal(metaContent(html, 'name', 'robots'), 'index,follow')
      assert.equal(metaContent(html, 'property', 'og:type'), 'article')
      assert.equal(metaContent(html, 'property', 'og:image'), 'https://www.kkynet.site/api/files/cover.png')
      assert.equal(metaContent(html, 'property', 'article:published_time'), '2026-12-01T08:00:00+08:00')
      assert.equal(metaContent(html, 'property', 'article:modified_time'), '2026-12-20T10:00:00+08:00')
      assert.equal(metaContent(html, 'property', 'article:author'), '测试作者')
      assert.equal(metaContent(html, 'property', 'article:section'), '分类A')
      assert.equal(metaContent(html, 'property', 'article:tag'), '标签A')
      assert.equal(metaContent(html, 'name', 'twitter:card'), 'summary_large_image')
    })
    check('文章 BlogPosting + BreadcrumbList JSON-LD，不编造作者 URL', () => {
      const blocks = jsonLdBlocks(html)
      const posting = blocks.find((b) => b['@type'] === 'BlogPosting')
      const crumbs = blocks.find((b) => b['@type'] === 'BreadcrumbList')
      assert.ok(posting && crumbs)
      assert.equal(posting.headline, 'Smoke Post 原始标题')
      assert.equal(posting.inLanguage, 'zh-CN')
      assert.equal(posting.author['@type'], 'Person')
      assert.equal(posting.author.name, '测试作者')
      assert.equal(posting.author.url, undefined)
      assert.equal(posting.mainEntityOfPage['@id'], 'https://www.kkynet.site/post/smoke-post')
      assert.deepEqual(posting.image, ['https://www.kkynet.site/api/files/cover.png'])
      assert.equal(posting.datePublished, '2026-12-01T08:00:00+08:00')
      assert.equal(posting.dateModified, '2026-12-20T10:00:00+08:00')
      assert.ok(crumbs.itemListElement.length >= 2)
      assert.equal(crumbs.itemListElement.at(-1).item, 'https://www.kkynet.site/post/smoke-post')
    })
    check('文章正文已 SSR 渲染并净化（无 script/onerror/javascript:，保留 KaTeX/highlight）', () => {
      const article = html.match(/<article[^>]*class="article-body"[^>]*>([\s\S]*?)<\/article>/i)
      assert.ok(article, '应存在 article-body')
      const body = article[1]
      assert.ok(!/<script/i.test(body))
      assert.ok(!/onerror/i.test(body))
      assert.ok(!/javascript:/i.test(body))
      // KaTeX 输出自带内联排版样式（可信库生成、净化之后注入）；作者手写的 color:red 样式必须被剥掉
      assert.ok(!/color:\s*red/i.test(body))
      assert.ok(body.includes('katex'))
      assert.ok(body.includes('hljs'))
      assert.ok(body.includes('id="heading-0"'))
      assert.ok(body.includes('第一节：标题'))
      assert.ok(!body.includes('<font'))
      assert.ok(body.includes('font unwrap'))
    })
    check('目录/日期由 SSR 输出且日期按站点时区', () => {
      assert.ok(html.includes('目录'))
      assert.ok(html.includes('2026/12/01'))
      assert.ok(html.includes('2026/12/20') || html.includes('2026/12/01'))
    })
    check('SSR 未调用计数接口/埋点接口', () => {
      assert.ok(!apiRequests.some((r) => /^\/api\/posts\/[0-9a-f-]{36}$/i.test(r.path)))
      assert.ok(!apiRequests.some((r) => r.path.startsWith('/api/analytics')))
    })
  }

  console.log('\n[4] 搜索页 / 文章列表 / 旧筛选 query')
  {
    const res = await request(ssrBase, '/posts?keyword=secret')
    const html = await res.text()
    check('搜索 200 + noindex,follow + 自 URL canonical + 无 JSON-LD/无 SearchAction', () => {
      assert.equal(res.status, 200)
      assert.match(html, /<title>搜索：secret - Smoke Blog<\/title>/)
      assert.equal(metaContent(html, 'name', 'robots'), 'noindex,follow')
      assert.equal(res.headers.get('x-robots-tag'), 'noindex')
      assert.equal(linkHref(html, 'canonical'), 'https://www.kkynet.site/posts?keyword=secret')
      assert.equal(metaContent(html, 'name', 'description'), null)
      assert.equal(jsonLdBlocks(html).length, 0)
      assertNoSearchAction(html)
      assert.ok(html.includes('搜索「secret」'))
      assert.ok(html.includes('Smoke Post 原始标题'))
      assert.ok(apiRequests.some((r) => r.path === '/api/posts/search' && r.query.keyword === 'secret'))
    })
    const list = await request(ssrBase, '/posts')
    const listHtml = await list.text()
    check('文章列表 200 + index + canonical /posts + CollectionPage JSON-LD', () => {
      assert.equal(list.status, 200)
      assert.equal(metaContent(listHtml, 'name', 'robots'), 'index,follow')
      assert.equal(linkHref(listHtml, 'canonical'), 'https://www.kkynet.site/posts')
      const blocks = jsonLdBlocks(listHtml)
      assert.ok(blocks.some((b) => b['@type'] === 'CollectionPage'))
      assert.ok(blocks.some((b) => b['@type'] === 'ItemList'))
    })
    const page2 = await request(ssrBase, '/posts?page=2')
    const page2Html = await page2.text()
    check('分页自规范 ?page=2', () => {
      assert.equal(page2.status, 200)
      assert.equal(linkHref(page2Html, 'canonical'), 'https://www.kkynet.site/posts?page=2')
    })
    const legacy1 = await request(ssrBase, '/posts?categoryId=cat-1')
    check('旧筛选 ?categoryId= 按 404 处理（不 301）', () => {
      assert.equal(legacy1.status, 404)
    })
    const legacy2 = await request(ssrBase, '/posts?tagId=tag-1&page=2')
    check('旧筛选 ?tagId= 按 404 处理（不 301）', () => {
      assert.equal(legacy2.status, 404)
    })
  }

  console.log('\n[5] 分类 / 标签 / 归档 / 专栏 / 隐私')
  {
    const cat = await request(ssrBase, '/categories/smoke-category')
    const catHtml = await cat.text()
    check('分类详情 200 + index + CollectionPage/ItemList/BreadcrumbList', () => {
      assert.equal(cat.status, 200)
      assert.match(catHtml, /<title>分类A - Smoke Blog<\/title>/)
      assert.equal(metaContent(catHtml, 'name', 'robots'), 'index,follow')
      assert.equal(linkHref(catHtml, 'canonical'), 'https://www.kkynet.site/categories/smoke-category')
      const blocks = jsonLdBlocks(catHtml)
      assert.ok(blocks.some((b) => b['@type'] === 'CollectionPage'))
      assert.ok(blocks.some((b) => b['@type'] === 'ItemList'))
      assert.ok(blocks.some((b) => b['@type'] === 'BreadcrumbList'))
      assert.ok(catHtml.includes('分类：分类A'))
    })
    const emptyCat = await request(ssrBase, '/categories/empty-category')
    const emptyCatHtml = await emptyCat.text()
    check('空分类 200 + noindex,follow', () => {
      assert.equal(emptyCat.status, 200)
      assert.equal(metaContent(emptyCatHtml, 'name', 'robots'), 'noindex,follow')
      assert.equal(metaContent(emptyCatHtml, 'name', 'description'), 'Smoke Blog 的分类「空分类」下暂时没有文章。')
    })
    const tag = await request(ssrBase, '/tags/smoke-tag')
    const tagHtml = await tag.text()
    check('标签详情 200 + index + canonical', () => {
      assert.equal(tag.status, 200)
      assert.match(tagHtml, /<title>标签A - Smoke Blog<\/title>/)
      assert.equal(metaContent(tagHtml, 'name', 'robots'), 'index,follow')
      assert.equal(linkHref(tagHtml, 'canonical'), 'https://www.kkynet.site/tags/smoke-tag')
    })
    const missingTag = await request(ssrBase, '/tags/missing-tag')
    const missingTagHtml = await missingTag.text()
    check('未知标签 404 + noindex', () => {
      assert.equal(missingTag.status, 404)
      assert.equal(metaContent(missingTagHtml, 'name', 'robots'), 'noindex')
      assert.equal(linkHref(missingTagHtml, 'canonical'), null)
    })
    const tagsWall = await request(ssrBase, '/tags')
    const tagsWallHtml = await tagsWall.text()
    check('标签墙 200 + index', () => {
      assert.equal(tagsWall.status, 200)
      assert.equal(metaContent(tagsWallHtml, 'name', 'robots'), 'index,follow')
      assert.equal(linkHref(tagsWallHtml, 'canonical'), 'https://www.kkynet.site/tags')
    })
    const categoriesWall = await request(ssrBase, '/categories')
    check('分类墙 200', () => assert.equal(categoriesWall.status, 200))
    const archive = await request(ssrBase, '/archive')
    const archiveHtml = await archive.text()
    check('归档 200 + 日期按站点时区 + 文章链接为 slug', () => {
      assert.equal(archive.status, 200)
      assert.match(archiveHtml, /<title>归档 - Smoke Blog<\/title>/)
      assert.equal(linkHref(archiveHtml, 'canonical'), 'https://www.kkynet.site/archive')
      assert.ok(archiveHtml.includes('12-01'))
      assert.ok(archiveHtml.includes('/post/smoke-post'))
    })
    check('归档 SSR 只加载第一页月份组 + 输出视口懒加载哨兵', () => {
      // 页头文章数使用 totalPosts（全部已发布文章数），不是已加载文章数
      assert.ok(archiveHtml.includes('共 2 篇文章'))
      // 第二页（更早）的月份组不在 SSR 首屏 HTML 中
      assert.ok(!archiveHtml.includes('更早的归档文章'))
      assert.ok(archiveHtml.includes('加载更早的归档'))
      assert.ok(
        apiRequests.some(
          (r) =>
            r.path === '/api/posts/archives/paged' &&
            r.query.page === '1' &&
            r.query.pageSize === '6',
        ),
      )
      // 旧的全量归档接口保留，但公开页不再调用
      assert.ok(!apiRequests.some((r) => r.path === '/api/posts/archives'))
    })
    const collections = await request(ssrBase, '/collections')
    const collectionsHtml = await collections.text()
    check('专栏列表 200 + CollectionPage/ItemList', () => {
      assert.equal(collections.status, 200)
      assert.ok(collectionsHtml.includes('专栏A'))
      const blocks = jsonLdBlocks(collectionsHtml)
      assert.ok(blocks.some((b) => b['@type'] === 'CollectionPage'))
      assert.ok(blocks.some((b) => b['@type'] === 'ItemList'))
    })
    check('专栏列表分页：页头用总数、渲染分页链接、SSR 只请求分页接口', () => {
      assert.ok(collectionsHtml.includes('共 13 个专栏'))
      assert.ok(collectionsHtml.includes('/collections?page=2'))
      assert.ok(
        apiRequests.some(
          (r) =>
            r.path === '/api/collections/paged' &&
            r.query.page === '1' &&
            r.query.pageSize === '12',
        ),
      )
      // 旧的全量专栏接口保留给后台，但公开列表不再调用
      assert.ok(!apiRequests.some((r) => r.path === '/api/collections'))
    })
    const collectionsPage2 = await request(ssrBase, '/collections?page=2')
    const collectionsPage2Html = await collectionsPage2.text()
    check('专栏列表 ?page=2 请求后端第 2 页并渲染对应页内容', () => {
      assert.equal(collectionsPage2.status, 200)
      assert.ok(collectionsPage2Html.includes('专栏B'))
      assert.ok(!collectionsPage2Html.includes('专栏A'))
      assert.ok(
        apiRequests.some(
          (r) =>
            r.path === '/api/collections/paged' &&
            r.query.page === '2' &&
            r.query.pageSize === '12',
        ),
      )
    })
    const collection = await request(ssrBase, '/collections/smoke-column')
    const collectionHtml = await collection.text()
    check('专栏详情 200 + canonical + CollectionPage/ItemList/Breadcrumb', () => {
      assert.equal(collection.status, 200)
      assert.match(collectionHtml, /<title>专栏A - Smoke Blog<\/title>/)
      assert.equal(linkHref(collectionHtml, 'canonical'), 'https://www.kkynet.site/collections/smoke-column')
      const blocks = jsonLdBlocks(collectionHtml)
      assert.ok(blocks.some((b) => b['@type'] === 'CollectionPage'))
      assert.ok(blocks.some((b) => b['@type'] === 'ItemList'))
      assert.ok(blocks.some((b) => b['@type'] === 'BreadcrumbList'))
    })
    check('专栏详情分页：页头用文章总数、跨页编号从 01 开始、SSR 只请求分页接口', () => {
      assert.ok(collectionHtml.includes('共 13 篇文章'))
      assert.match(collectionHtml, /class="order"[^>]*>\s*01\s*</)
      assert.ok(
        apiRequests.some(
          (r) =>
            r.path === '/api/collections/smoke-column/paged' &&
            r.query.page === '1' &&
            r.query.pageSize === '12',
        ),
      )
      assert.ok(!apiRequests.some((r) => r.path === '/api/collections/smoke-column'))
    })
    const collectionPage2 = await request(ssrBase, '/collections/smoke-column?page=2')
    const collectionPage2Html = await collectionPage2.text()
    check('专栏详情 ?page=2 请求后端第 2 页并渲染对应文章（跨页连续编号）', () => {
      assert.equal(collectionPage2.status, 200)
      assert.ok(collectionPage2Html.includes('第二页文章'))
      assert.ok(!collectionPage2Html.includes('Smoke Post 原始标题'))
      assert.ok(
        apiRequests.some(
          (r) =>
            r.path === '/api/collections/smoke-column/paged' &&
            r.query.page === '2' &&
            r.query.pageSize === '12',
        ),
      )
      // 第二页第一篇在专栏中的序号应为 13（跨页连续编号）
      assert.match(collectionPage2Html, /class="order"[^>]*>\s*13\s*</)
    })
    const paperHeaders = { Cookie: 'blog-ui-theme=paper; blog-ui-mode=ink' }
    const paperArchive = await request(ssrBase, '/archive', { headers: paperHeaders })
    const paperArchiveHtml = await paperArchive.text()
    check('墨纸主题归档：首屏只渲染第一页 + 输出懒加载哨兵', () => {
      assert.equal(paperArchive.status, 200)
      assert.match(paperArchiveHtml, /class="pp-archive-page"/)
      assert.ok(paperArchiveHtml.includes('加载更早的归档'))
      assert.ok(!paperArchiveHtml.includes('更早的归档文章'))
    })
    const paperCollections = await request(ssrBase, '/collections?page=2', {
      headers: paperHeaders,
    })
    const paperCollectionsHtml = await paperCollections.text()
    check('墨纸主题专栏列表：?page=2 渲染对应页 + 总数 + 纸媒分页器', () => {
      assert.equal(paperCollections.status, 200)
      assert.ok(paperCollectionsHtml.includes('专栏B'))
      assert.ok(!paperCollectionsHtml.includes('专栏A'))
      assert.ok(paperCollectionsHtml.includes('13 个系列'))
      assert.ok(paperCollectionsHtml.includes('pp-pager'))
    })
    const paperCollection = await request(ssrBase, '/collections/smoke-column?page=2', {
      headers: paperHeaders,
    })
    const paperCollectionHtml = await paperCollection.text()
    check('墨纸主题专栏详情：?page=2 渲染对应文章 + 跨页编号 + 纸媒分页器', () => {
      assert.equal(paperCollection.status, 200)
      assert.ok(paperCollectionHtml.includes('第二页文章'))
      assert.ok(paperCollectionHtml.includes('13 篇'))
      assert.match(paperCollectionHtml, /class="pp-reading-num"[^>]*>\s*13\s*</)
      assert.ok(paperCollectionHtml.includes('pp-pager'))
    })

    // 单页（数据量小于每页条数）时专栏页仍显示分页器，避免本地只有少量专栏时看不到分页入口
    collectionsTotal = 2
    const singleCollections = await request(ssrBase, '/collections')
    const singleCollectionsHtml = await singleCollections.text()
    check('专栏列表只有一页时也渲染分页器（Aurora）', () => {
      assert.equal(singleCollections.status, 200)
      assert.ok(singleCollectionsHtml.includes('共 2 个专栏'))
      assert.match(singleCollectionsHtml, /class="pagination"/)
      assert.ok(!singleCollectionsHtml.includes('/collections?page=2'))
    })
    const paperSingleCollections = await request(ssrBase, '/collections', {
      headers: paperHeaders,
    })
    const paperSingleCollectionsHtml = await paperSingleCollections.text()
    check('墨纸主题专栏列表只有一页时也渲染分页器', () => {
      assert.equal(paperSingleCollections.status, 200)
      assert.ok(paperSingleCollectionsHtml.includes('2 个系列'))
      assert.ok(paperSingleCollectionsHtml.includes('pp-pager'))
    })

    collectionPostsTotal = 1
    const singleCollection = await request(ssrBase, '/collections/smoke-column')
    const singleCollectionHtml = await singleCollection.text()
    check('专栏详情只有一页时也渲染分页器（Aurora）', () => {
      assert.equal(singleCollection.status, 200)
      assert.ok(singleCollectionHtml.includes('共 1 篇文章'))
      assert.match(singleCollectionHtml, /class="pagination"/)
    })
    const paperSingleCollection = await request(ssrBase, '/collections/smoke-column', {
      headers: paperHeaders,
    })
    const paperSingleCollectionHtml = await paperSingleCollection.text()
    check('墨纸主题专栏详情只有一页时也渲染分页器', () => {
      assert.equal(paperSingleCollection.status, 200)
      assert.ok(paperSingleCollectionHtml.includes('1 篇'))
      assert.ok(paperSingleCollectionHtml.includes('pp-pager'))
    })
    collectionsTotal = 13
    collectionPostsTotal = 13

    const missingCollection = await request(ssrBase, '/collections/missing')
    check('未知专栏 404', () => assert.equal(missingCollection.status, 404))
    const privacy = await request(ssrBase, '/privacy')
    const privacyHtml = await privacy.text()
    check('隐私页 SSR 200 + 内容/主题 Cookie 披露 + index', () => {
      assert.equal(privacy.status, 200)
      assert.match(privacyHtml, /<title>隐私与统计 - Smoke Blog<\/title>/)
      assert.equal(linkHref(privacyHtml, 'canonical'), 'https://www.kkynet.site/privacy')
      assert.equal(metaContent(privacyHtml, 'name', 'robots'), 'index,follow')
      assert.ok(privacyHtml.includes('隐私与统计'))
      assert.ok(privacyHtml.includes('blog_vid'))
      assert.ok(privacyHtml.includes('blog-ui-theme'))
      assert.ok(privacyHtml.includes('blog-ui-mode'))
    })
  }

  console.log('\n[6] 404 / 旧 GUID / 后台不 SSR / 规范化 301 / 5xx')
  {
    const oldGuid = await request(ssrBase, `/post/${guid}`)
    const oldGuidHtml = await oldGuid.text()
    check('旧 GUID 文章 404（不 200、不 301）', () => {
      assert.equal(oldGuid.status, 404)
      assert.equal(metaContent(oldGuidHtml, 'name', 'robots'), 'noindex')
      assert.ok(oldGuidHtml.includes('文章不存在'))
      assert.ok(!oldGuidHtml.includes('BlogPosting'))
    })
    const unknown = await request(ssrBase, '/this-page-does-not-exist')
    const unknownHtml = await unknown.text()
    check('未知公开路径 404 + 主题化 404 + noindex', () => {
      assert.equal(unknown.status, 404)
      assert.equal(metaContent(unknownHtml, 'name', 'robots'), 'noindex')
      assert.equal(unknown.headers.get('x-robots-tag'), 'noindex')
      assert.ok(unknownHtml.includes('页面不存在'))
      assert.match(unknownHtml, /<title>页面不存在 - Smoke Blog<\/title>/)
    })
    const slash = await request(ssrBase, '/post/smoke-post/')
    check('尾斜杠 301 去斜杠（保留 query）', () => {
      assert.equal(slash.status, 301)
      assert.equal(slash.headers.get('location'), '/post/smoke-post')
    })
    const upper = await request(ssrBase, '/post/SMOKE-POST?utm_source=x')
    check('大写路径 301 小写（保留 query）', () => {
      assert.equal(upper.status, 301)
      assert.equal(upper.headers.get('location'), '/post/smoke-post?utm_source=x')
    })
    const indexHtml = await request(ssrBase, '/index.html')
    check('/index.html 301 → /', () => {
      assert.equal(indexHtml.status, 301)
      assert.equal(indexHtml.headers.get('location'), '/')
    })
    for (const privatePath of ['/admin', '/admin/posts', '/me', '/login', '/auth/callback']) {
      const res = await request(ssrBase, privatePath)
      check(`SSR 不服务私有路由 ${privatePath}（404）`, () => {
        assert.equal(res.status, 404)
        assert.equal(res.headers.get('x-robots-tag'), 'noindex')
      })
    }
    const boom = await request(ssrBase, '/posts?keyword=boom')
    const boomHtml = await boom.text()
    check('上游只读 API 失败 → 502（不伪造 200 空壳、不泄漏内部错误）', () => {
      assert.equal(boom.status, 502)
      assert.equal(boom.headers.get('cache-control'), 'no-store')
      assert.ok(boomHtml.includes('noindex'))
      assert.ok(!boomHtml.includes('mock upstream exploded'))
      assert.ok(!boomHtml.includes(INTERNAL_TOKEN))
      assert.ok(!boomHtml.includes('webapi'))
    })
    const health = await request(ssrBase, '/healthz')
    const healthBody = await health.json()
    check('/healthz 200 + 版本信息', () => {
      assert.equal(health.status, 200)
      assert.equal(healthBody.status, 'ok')
      assert.equal(healthBody.version, 'smoke')
      assert.equal(healthBody.gitSha, 'deadbeefdeadbeef')
    })
  }

  console.log('\n[7] SSR→API 调用约束')
  {
    check('所有 SSR API 请求均不带用户 Authorization', () => {
      assert.ok(apiRequests.length > 0)
      assert.ok(apiRequests.every((r) => r.authorization === undefined))
    })
    check('所有 SSR API 请求均携带 X-SSR-Internal-Token', () => {
      assert.ok(apiRequests.every((r) => r.internalToken === INTERNAL_TOKEN))
    })
    check('从未调用计数文章详情接口 /api/posts/{guid}', () => {
      assert.ok(!apiRequests.some((r) => /^\/api\/posts\/[0-9a-f-]{36}$/i.test(r.path)))
    })
    check('从未调用埋点接口', () => {
      assert.ok(!apiRequests.some((r) => r.path.startsWith('/api/analytics')))
    })
    check('文章详情只走 /api/posts/by-slug/{slug}', () => {
      assert.ok(apiRequests.some((r) => r.path === '/api/posts/by-slug/smoke-post'))
    })
    check('公开专栏/归档只调用分页接口（旧全量接口保留但 SSR 不再调用）', () => {
      // 首页侧栏只取前 3 个专栏
      assert.ok(
        apiRequests.some(
          (r) => r.path === '/api/collections/paged' && r.query.pageSize === '3',
        ),
      )
      assert.ok(!apiRequests.some((r) => r.path === '/api/posts/archives'))
      assert.ok(!apiRequests.some((r) => r.path === '/api/collections'))
      assert.ok(!apiRequests.some((r) => r.path === '/api/collections/smoke-column'))
    })
  }

  console.log(`\n全部通过：${passed} 项检查`)
} catch (error) {
  exitCode = 1
  console.error('\nSSR 冒烟失败：', error)
  if (ssrLogs.length) console.error('\nSSR 日志：\n' + ssrLogs.join(''))
} finally {
  if (ssrProcess) {
    ssrProcess.kill('SIGTERM')
    await sleep(300)
    if (!ssrProcess.killed) ssrProcess.kill('SIGKILL')
  }
  await new Promise((r) => mockApi.close(r))
  process.exit(exitCode)
}
