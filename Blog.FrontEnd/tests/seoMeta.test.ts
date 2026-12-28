import { test } from 'node:test'
import assert from 'node:assert/strict'
import {
  AUTO_DESCRIPTION_MAX_CHARS,
  ROBOTS_INDEX,
  ROBOTS_NOINDEX,
  ROBOTS_NOINDEX_FOLLOW,
  ROBOTS_PRIVATE,
  buildHeadEntries,
  buildPageSeo,
  markdownToPlainText,
  normalizePageNumber,
  normalizePublicBaseUrl,
  resolveOgImageUrl,
  resolvePostDescription,
  serializeJsonLd,
  truncateText,
} from '../src/seo/meta.ts'
import { resolveCurrentSeo, resolvePageSeoKind } from '../src/seo/current.ts'

const BASE = 'https://www.kkynet.site'
const SITE = {
  siteName: '测试站点',
  siteDescription: '站点描述',
  siteDefaultOgImage: '/api/files/default-og.png',
  siteVerificationGoogle: 'g-token',
  siteVerificationBing: 'b-token',
  siteVerificationBaidu: 'baidu-token',
  socialLinks: [
    { name: 'GitHub', url: 'https://github.com/example', isVisible: true },
    { name: '隐藏', url: 'https://hidden.example', isVisible: false },
    { name: '非法', url: 'javascript:alert(1)', isVisible: true },
  ],
}

const post = {
  id: 'p1',
  title: '原始标题',
  slug: 'hello-world',
  content: '正文内容，带 **加粗** 与 `代码`。\n\n## 标题',
  summary: '',
  coverImage: '/api/files/cover.png',
  seoTitle: null as string | null,
  metaDescription: null as string | null,
  ogImage: null as string | null,
  categoryId: 'c1',
  categoryName: '后端',
  categorySlug: 'backend',
  tags: [{ id: 't1', name: 'Vue', slug: 'vue', postCount: 1, version: 1 }],
  collections: [],
  authorId: 'a1',
  authorName: '作者甲',
  authorAvatar: '',
  createdByUserId: 'u1',
  publishedAt: '2026-12-01T08:00:00+08:00',
  updatedAt: '2026-12-20T10:00:00+08:00',
  viewCount: 1,
  wordCount: 100,
  version: 1,
}

test('规范域名：只接受 http(s) origin，拒绝路径/查询/凭据/非法协议', () => {
  assert.equal(normalizePublicBaseUrl('https://www.kkynet.site/'), 'https://www.kkynet.site')
  assert.equal(normalizePublicBaseUrl(' https://www.kkynet.site '), 'https://www.kkynet.site')
  assert.equal(normalizePublicBaseUrl('http://localhost:8080'), 'http://localhost:8080')
  assert.equal(normalizePublicBaseUrl('https://www.kkynet.site/path'), '')
  assert.equal(normalizePublicBaseUrl('https://www.kkynet.site?x=1'), '')
  assert.equal(normalizePublicBaseUrl('https://user:pass@www.kkynet.site'), '')
  assert.equal(normalizePublicBaseUrl('ftp://www.kkynet.site'), '')
  assert.equal(normalizePublicBaseUrl(''), '')
})

test('首页：站点名/描述、canonical、WebSite+Person、无 SearchAction', () => {
  const seo = buildPageSeo({ kind: { kind: 'home' }, site: SITE, baseUrl: BASE })
  assert.equal(seo.pageKind, 'home')
  assert.equal(seo.title, '测试站点')
  assert.equal(seo.description, '站点描述')
  assert.equal(seo.canonical, 'https://www.kkynet.site/')
  assert.equal(seo.robots, ROBOTS_INDEX)
  assert.equal(seo.ogType, 'website')
  assert.equal(seo.ogImage, 'https://www.kkynet.site/api/files/default-og.png')
  assert.equal(seo.rssUrl, 'https://www.kkynet.site/rss.xml')
  const types = seo.jsonLd.map((item) => item['@type'])
  assert.deepEqual(types, ['WebSite', 'Person'])
  const website = seo.jsonLd[0] as Record<string, unknown>
  assert.equal(website.url, 'https://www.kkynet.site/')
  assert.equal(website.inLanguage, 'zh-CN')
  assert.equal(website.potentialAction, undefined)
  const person = seo.jsonLd[1] as Record<string, unknown>
  assert.deepEqual(person.sameAs, ['https://github.com/example'])
  assert.ok(!JSON.stringify(seo).includes('SearchAction'))
  // 首页分页自规范
  const page2 = buildPageSeo({ kind: { kind: 'home', page: 2 }, site: SITE, baseUrl: BASE })
  assert.equal(page2.canonical, 'https://www.kkynet.site/?page=2')
})

test('首页无站点描述时回退站点名；无规范域名时不产出绝对 URL', () => {
  const seo = buildPageSeo({
    kind: { kind: 'home' },
    site: { siteName: '只有名字' },
    baseUrl: '',
  })
  assert.equal(seo.description, '只有名字')
  assert.equal(seo.canonical, undefined)
  assert.equal(seo.ogImage, undefined)
  assert.equal(seo.rssUrl, undefined)
})

test('文章：SeoTitle 优先、描述回退顺序、canonical、OG article', () => {
  const seo = buildPageSeo({ kind: { kind: 'post', post }, site: SITE, baseUrl: BASE })
  assert.equal(seo.title, '原始标题 - 测试站点')
  assert.equal(seo.description, '正文内容，带 加粗 与 代码。 标题')
  assert.equal(seo.canonical, 'https://www.kkynet.site/post/hello-world')
  assert.equal(seo.robots, ROBOTS_INDEX)
  assert.equal(seo.ogType, 'article')
  assert.equal(seo.ogImage, 'https://www.kkynet.site/api/files/cover.png')
  assert.equal(seo.article?.publishedTime, '2026-12-01T08:00:00+08:00')
  assert.equal(seo.article?.modifiedTime, '2026-12-20T10:00:00+08:00')
  assert.equal(seo.article?.author, '作者甲')
  assert.equal(seo.article?.section, '后端')
  assert.deepEqual(seo.article?.tags, ['Vue'])

  const custom = buildPageSeo({
    kind: {
      kind: 'post',
      post: { ...post, seoTitle: '自定义 SEO 标题', metaDescription: '自定义描述', summary: '摘要' },
    },
    site: SITE,
    baseUrl: BASE,
  })
  assert.equal(custom.title, '自定义 SEO 标题 - 测试站点')
  assert.equal(custom.description, '自定义描述')

  const withSummary = buildPageSeo({
    kind: { kind: 'post', post: { ...post, summary: '摘要优先于正文' } },
    site: SITE,
    baseUrl: BASE,
  })
  assert.equal(withSummary.description, '摘要优先于正文')
})

test('文章描述：显式字段不做静默截断；自动回退按 120 字截断', () => {
  const longDescription = '长'.repeat(300)
  const seo = buildPageSeo({
    kind: { kind: 'post', post: { ...post, metaDescription: longDescription } },
    site: SITE,
    baseUrl: BASE,
  })
  assert.equal(seo.description, longDescription)

  const longMarkdown = '正'.repeat(200)
  const fallback = resolvePostDescription({ content: longMarkdown })
  assert.equal([...fallback].length, AUTO_DESCRIPTION_MAX_CHARS + 1)
  assert.ok(fallback.endsWith('…'))
  assert.equal(resolvePostDescription({ metaDescription: ' 显式 ', content: longMarkdown }), '显式')
  assert.equal(resolvePostDescription({ summary: ' 摘要 ', content: longMarkdown }), '摘要')
})

test('文章 OG 图回退：OgImage → 封面 → 站点默认', () => {
  const withOg = buildPageSeo({
    kind: { kind: 'post', post: { ...post, ogImage: '/api/files/og.png' } },
    site: SITE,
    baseUrl: BASE,
  })
  assert.equal(withOg.ogImage, 'https://www.kkynet.site/api/files/og.png')

  const noCover = buildPageSeo({
    kind: { kind: 'post', post: { ...post, coverImage: '' } },
    site: SITE,
    baseUrl: BASE,
  })
  assert.equal(noCover.ogImage, 'https://www.kkynet.site/api/files/default-og.png')

  const hostile = buildPageSeo({
    kind: { kind: 'post', post: { ...post, coverImage: 'javascript:alert(1)' } },
    site: SITE,
    baseUrl: BASE,
  })
  assert.equal(hostile.ogImage, 'https://www.kkynet.site/api/files/default-og.png')
  assert.equal(resolveOgImageUrl(BASE, '//evil.example/x.png'), undefined)
  assert.equal(resolveOgImageUrl(BASE, '/api/files/x.png'), 'https://www.kkynet.site/api/files/x.png')
})

test('文章 JSON-LD：BlogPosting + BreadcrumbList，inLanguage、作者无 URL', () => {
  const seo = buildPageSeo({ kind: { kind: 'post', post }, site: SITE, baseUrl: BASE })
  const posting = seo.jsonLd.find((item) => item['@type'] === 'BlogPosting') as Record<string, unknown>
  const crumbs = seo.jsonLd.find((item) => item['@type'] === 'BreadcrumbList') as {
    itemListElement: Array<{ position: number; name: string; item: string }>
  }
  assert.ok(posting)
  assert.ok(crumbs)
  assert.equal(posting.headline, '原始标题')
  assert.equal(posting.inLanguage, 'zh-CN')
  assert.equal((posting.author as Record<string, unknown>).name, '作者甲')
  assert.equal((posting.author as Record<string, unknown>).url, undefined)
  assert.equal((posting.mainEntityOfPage as Record<string, unknown>)['@id'], 'https://www.kkynet.site/post/hello-world')
  assert.deepEqual(posting.image, ['https://www.kkynet.site/api/files/cover.png'])
  assert.equal(posting.datePublished, '2026-12-01T08:00:00+08:00')
  assert.equal(posting.dateModified, '2026-12-20T10:00:00+08:00')
  assert.deepEqual(
    crumbs.itemListElement.map((item) => item.name),
    ['首页', '后端', '原始标题'],
  )
  assert.equal(crumbs.itemListElement.at(-1)?.item, 'https://www.kkynet.site/post/hello-world')
})

test('搜索页：noindex,follow、自 URL canonical、无描述/无 JSON-LD', () => {
  const seo = buildPageSeo({
    kind: { kind: 'post-list', keyword: ' vue ', page: 2 },
    site: SITE,
    baseUrl: BASE,
  })
  assert.equal(seo.title, '搜索：vue - 测试站点')
  assert.equal(seo.robots, ROBOTS_NOINDEX_FOLLOW)
  assert.equal(seo.description, undefined)
  assert.equal(seo.ogDescription, undefined)
  assert.equal(seo.canonical, 'https://www.kkynet.site/posts?keyword=vue&page=2')
  assert.deepEqual(seo.jsonLd, [])
  assert.equal(seo.rssUrl, undefined)
  assert.equal(seo.verification?.google, 'g-token')
})

test('文章列表：index、分页自规范、CollectionPage + ItemList', () => {
  const items = [
    { id: 'p1', title: 'A', slug: 'a', summary: '', coverImage: '', categoryId: null, categoryName: null, categorySlug: null, tags: [], collections: [], publishedAt: null, viewCount: 0 },
  ]
  const seo = buildPageSeo({ kind: { kind: 'post-list', page: 3, items }, site: SITE, baseUrl: BASE })
  assert.equal(seo.title, '文章列表 - 测试站点')
  assert.equal(seo.description, '站点描述')
  assert.equal(seo.robots, ROBOTS_INDEX)
  assert.equal(seo.canonical, 'https://www.kkynet.site/posts?page=3')
  const types = seo.jsonLd.map((item) => item['@type'])
  assert.deepEqual(types, ['CollectionPage', 'ItemList'])
  const list = seo.jsonLd[1] as { itemListElement: Array<{ url: string }> }
  assert.equal(list.itemListElement[0]?.url, 'https://www.kkynet.site/post/a')
})

test('分类/标签：有内容 index、空页 noindex,follow、CollectionPage/ItemList/BreadcrumbList', () => {
  const items = [
    { id: 'p1', title: 'A', slug: 'a', summary: '', coverImage: '', categoryId: null, categoryName: null, categorySlug: null, tags: [], collections: [], publishedAt: null, viewCount: 0 },
  ]
  const filled = buildPageSeo({
    kind: { kind: 'tag', name: 'Vue', slug: 'vue', page: 2, total: 1, items },
    site: SITE,
    baseUrl: BASE,
  })
  assert.equal(filled.title, 'Vue - 测试站点')
  assert.equal(filled.robots, ROBOTS_INDEX)
  assert.equal(filled.canonical, 'https://www.kkynet.site/tags/vue?page=2')
  const types = filled.jsonLd.map((item) => item['@type'])
  assert.deepEqual(types, ['CollectionPage', 'ItemList', 'BreadcrumbList'])

  const empty = buildPageSeo({
    kind: { kind: 'category', name: '空', slug: 'empty', total: 0, items: [] },
    site: SITE,
    baseUrl: BASE,
  })
  assert.equal(empty.robots, ROBOTS_NOINDEX_FOLLOW)
  assert.equal(empty.canonical, 'https://www.kkynet.site/categories/empty')
  const emptyTypes = empty.jsonLd.map((item) => item['@type'])
  assert.deepEqual(emptyTypes, ['CollectionPage', 'BreadcrumbList'])
  assert.equal(empty.rssUrl, undefined)
})

test('标签墙/分类墙：空列表 noindex,follow', () => {
  assert.equal(
    buildPageSeo({ kind: { kind: 'tags', count: 0 }, site: SITE, baseUrl: BASE }).robots,
    ROBOTS_NOINDEX_FOLLOW,
  )
  assert.equal(
    buildPageSeo({ kind: { kind: 'categories', count: 2 }, site: SITE, baseUrl: BASE }).robots,
    ROBOTS_INDEX,
  )
})

test('专栏详情/列表、归档、隐私页基本元数据与 JSON-LD', () => {
  const detail = {
    id: 'c1',
    title: '专栏甲',
    slug: 'col-a',
    description: '',
    coverImage: '/api/files/c.png',
    sortOrder: 1,
    isPublished: true,
    postCount: 1,
    version: 1,
    posts: [
      { id: 'p1', title: 'A', slug: 'a', summary: '', coverImage: '', publishedAt: null, viewCount: 0, sortOrder: 1 },
    ],
  }
  const seo = buildPageSeo({ kind: { kind: 'collection', detail }, site: SITE, baseUrl: BASE })
  assert.equal(seo.title, '专栏甲 - 测试站点')
  assert.equal(seo.description, '站点描述')
  assert.equal(seo.canonical, 'https://www.kkynet.site/collections/col-a')
  assert.equal(seo.ogImage, 'https://www.kkynet.site/api/files/c.png')
  const types = seo.jsonLd.map((item) => item['@type'])
  assert.deepEqual(types, ['CollectionPage', 'ItemList', 'BreadcrumbList'])

  const list = buildPageSeo({
    kind: { kind: 'collections', count: 1, collections: [{ title: '专栏甲', slug: 'col-a' }] },
    site: SITE,
    baseUrl: BASE,
  })
  assert.equal(list.title, '专栏 - 测试站点')
  assert.equal(list.canonical, 'https://www.kkynet.site/collections')

  const archive = buildPageSeo({ kind: { kind: 'archive' }, site: SITE, baseUrl: BASE })
  assert.equal(archive.title, '归档 - 测试站点')
  assert.equal(archive.canonical, 'https://www.kkynet.site/archive')

  const privacy = buildPageSeo({ kind: { kind: 'privacy' }, site: SITE, baseUrl: BASE })
  assert.equal(privacy.title, '隐私与统计 - 测试站点')
  assert.equal(privacy.canonical, 'https://www.kkynet.site/privacy')
  assert.equal(privacy.robots, ROBOTS_INDEX)
})

test('404/错误/私有页：noindex、无 canonical/JSON-LD', () => {
  const notFound = buildPageSeo({ kind: { kind: 'not-found' }, site: SITE, baseUrl: BASE })
  assert.equal(notFound.title, '页面不存在 - 测试站点')
  assert.equal(notFound.robots, ROBOTS_NOINDEX)
  assert.equal(notFound.canonical, undefined)
  assert.deepEqual(notFound.jsonLd, [])
  assert.equal(notFound.rssUrl, undefined)

  const error = buildPageSeo({ kind: { kind: 'error' }, site: SITE, baseUrl: BASE })
  assert.equal(error.robots, ROBOTS_PRIVATE)
  assert.equal(error.verification, undefined)

  const priv = buildPageSeo({ kind: { kind: 'private', title: '登录' }, site: SITE, baseUrl: BASE })
  assert.equal(priv.title, '登录 - 测试站点')
  assert.equal(priv.robots, ROBOTS_PRIVATE)
  assert.equal(priv.canonical, undefined)
  assert.equal(priv.description, undefined)
  assert.equal(priv.verification, undefined)
})

test('buildHeadEntries：输出唯一 title/meta/link/script，JSON-LD 已转义', () => {
  const seo = buildPageSeo({ kind: { kind: 'post', post }, site: SITE, baseUrl: BASE })
  const head = buildHeadEntries(seo)
  assert.equal(head.title, '原始标题 - 测试站点')
  const metaByKey = new Map(head.meta.map((item) => [item.key, item]))
  assert.equal(metaByKey.get('description')?.content, seo.description)
  assert.equal(metaByKey.get('robots')?.content, 'index,follow')
  assert.equal(metaByKey.get('og:type')?.content, 'article')
  assert.equal(metaByKey.get('og:url')?.content, seo.canonical)
  assert.equal(metaByKey.get('article:published_time')?.content, '2026-12-01T08:00:00+08:00')
  assert.equal(metaByKey.get('article:tag:0')?.content, 'Vue')
  assert.equal(metaByKey.get('google-site-verification')?.content, 'g-token')
  assert.equal(metaByKey.get('keywords'), undefined)
  assert.equal(head.link.find((item) => item.rel === 'canonical')?.href, seo.canonical)
  const rss = head.link.find((item) => item.rel === 'alternate')
  assert.equal(rss?.href, 'https://www.kkynet.site/rss.xml')
  assert.equal(rss?.type, 'application/rss+xml')
  assert.equal(head.script.length, 2)
  assert.ok(head.script.every((item) => item.type === 'application/ld+json'))
  assert.ok(head.script.every((item) => !item.innerHTML.includes('<')))
  assert.doesNotThrow(() => JSON.parse(head.script[0]!.innerHTML))
})

test('JSON-LD 序列化：转义 </script> 等危险序列且仍可还原', () => {
  const payload = { text: '</script><script>alert(1)</script>', amp: 'a&b', line: '\u2028' }
  const serialized = serializeJsonLd(payload)
  assert.ok(!serialized.includes('<'))
  assert.ok(!serialized.includes('>'))
  assert.ok(!serialized.includes('&'))
  assert.ok(!serialized.includes('\u2028'))
  assert.deepEqual(JSON.parse(serialized), payload)
})

test('Markdown 纯文本回退与截断工具', () => {
  assert.equal(
    markdownToPlainText('# 标题\n\n[链接](https://x) 和 ![图](/a.png) `code` <b>html</b>'),
    '标题 链接 和 code html',
  )
  assert.equal(truncateText('一二三四五', 3), '一二三…')
  assert.equal(truncateText('abc', 3), 'abc')
  assert.equal(normalizePageNumber(undefined), 1)
  assert.equal(normalizePageNumber('0'), 1)
  assert.equal(normalizePageNumber('3.9'), 3)
  assert.equal(normalizePageNumber('abc'), 1)
})


test('resolveCurrentSeo：按路由 + 预取数据解析页面种类（私有/404/搜索/首页）', () => {
  const site = { config: { siteName: '测试站点', siteDescription: '描述' } as never, socialLinks: [] }
  const privateRoute = { name: 'login', meta: { title: '登录' }, params: {}, query: {} }
  const priv = resolveCurrentSeo({
    route: privateRoute,
    site,
    entries: {},
    publicBaseUrl: BASE,
    defaultSiteName: 'fallback',
  })
  assert.equal(priv.title, '登录 - 测试站点')
  assert.equal(priv.robots, ROBOTS_PRIVATE)
  assert.equal(priv.canonical, undefined)

  const postNotFound = resolvePageSeoKind(
    { name: 'post-detail', meta: { public: true }, params: { slug: 'old-guid' }, query: {} },
    { 'post-detail|old-guid|': { status: 'not-found' } },
  )
  assert.deepEqual(postNotFound, { kind: 'not-found' })

  const search = resolveCurrentSeo({
    route: {
      name: 'post-list',
      meta: { public: true },
      params: {},
      query: { keyword: 'vue', categoryId: undefined },
    },
    site,
    entries: {
      'post-list||categoryId=&keyword=vue': {
        status: 'ok',
        data: { result: { items: [], total: 0, page: 1, pageSize: 12, totalPages: 0 } },
      },
    },
    publicBaseUrl: BASE,
    defaultSiteName: 'fallback',
  })
  assert.equal(search.title, '搜索：vue - 测试站点')
  assert.equal(search.robots, ROBOTS_NOINDEX_FOLLOW)
  assert.equal(search.canonical, 'https://www.kkynet.site/posts?keyword=vue')

  const home = resolveCurrentSeo({
    route: { name: 'home', meta: { public: true }, params: {}, query: {} },
    site: { config: null, socialLinks: [] },
    entries: {
      'home||': {
        status: 'ok',
        data: { result: { items: [], total: 0, page: 1, pageSize: 12, totalPages: 0 }, tags: [], collections: [] },
      },
    },
    publicBaseUrl: BASE,
    defaultSiteName: '兜底站点',
  })
  assert.equal(home.title, '兜底站点')
  assert.equal(home.canonical, 'https://www.kkynet.site/')
  assert.equal(home.jsonLd[0]?.['@type'], 'WebSite')

  const errorSeo = resolvePageSeoKind(
    { name: 'home', meta: { public: true }, params: {}, query: {} },
    { 'home||': { status: 'error' } },
  )
  assert.deepEqual(errorSeo, { kind: 'error' })
})
