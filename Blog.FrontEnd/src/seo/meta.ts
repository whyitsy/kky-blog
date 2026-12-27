/**
 * 公开页 SEO / head 的唯一纯函数构建器（不依赖 Vue、不读环境变量，可在 Node 下单测）。
 *
 * 设计：
 *   1. `buildPageSeo` 只吃「页面种类 + 站点配置 + 规范域名」，产出标题/描述/canonical/robots/OG/JSON-LD；
 *   2. `buildHeadEntries` 把 PageSeo 转成 `@unhead/vue` 的 reactive head 输入
 *      （title / meta / link / script），SSR 与浏览器 hydrate 用完全相同的一份数据；
 *   3. 绝对 URL 一律来自调用方传入的 `SITE_PUBLIC_BASE_URL`（SSR 运行时 env；浏览器来自 SSR 注入的
 *      runtime state），绝不在这里回退 localhost；
 *   4. 不在标题/描述上做静默截断：SEO 字段按后台填写原样输出；只有「正文纯文本自动回退」按 120 字派生；
 *   5. 不输出 SearchAction、meta keywords、外部平台数据；站长验证码只输出站点配置里的静态值。
 */

import type {
  CollectionDetailDto,
  PostDetailDto,
  PostListItemDto,
} from '../types/index.ts'
import { formatDocumentTitle } from '../utils/documentTitle.ts'
import {
  categoryPath,
  homePagePath,
  postListPath,
  postPath,
  tagPath,
  taxonomyPagePath,
} from '../utils/seo.ts'

export const ROBOTS_INDEX = 'index,follow'
export const ROBOTS_NOINDEX_FOLLOW = 'noindex,follow'
export const ROBOTS_NOINDEX = 'noindex'
export const ROBOTS_PRIVATE = 'noindex,nofollow'

/** 从正文 Markdown 生成纯文本回退描述时的长度（按 Unicode 码点计） */
export const AUTO_DESCRIPTION_MAX_CHARS = 120
/** 站点默认名（站点配置不可用时的最后兜底；与后端 SEO 服务的 "My Blog" 对齐） */
export const SEO_FALLBACK_SITE_NAME = 'My Blog'

export interface SeoConfigInput {
  siteName?: string | null
  siteDescription?: string | null
  siteDefaultOgImage?: string | null
  siteVerificationGoogle?: string | null
  siteVerificationBing?: string | null
  siteVerificationBaidu?: string | null
  socialLinks?: ReadonlyArray<{ name?: string; url: string; isVisible?: boolean }>
}

export interface SeoCollectionPost {
  title: string
  slug: string
}

export type PageSeoKind =
  | { kind: 'home'; page?: number; posts?: readonly PostListItemDto[] }
  | { kind: 'post'; post: PostDetailDto; routeSlug?: string }
  | {
      kind: 'post-list'
      page?: number
      keyword?: string
      items?: readonly PostListItemDto[]
    }
  | { kind: 'tags'; count: number }
  | { kind: 'categories'; count: number }
  | {
      kind: 'tag' | 'category'
      name: string
      slug: string
      page?: number
      total: number
      items?: readonly PostListItemDto[]
    }
  | {
      kind: 'archive'
      count?: number
      items?: readonly { title: string; slug: string }[]
    }
  | {
      kind: 'collections'
      count: number
      collections?: readonly SeoCollectionPost[]
    }
  | { kind: 'collection'; detail: CollectionDetailDto }
  | { kind: 'privacy' }
  | { kind: 'not-found' }
  | { kind: 'error' }
  | { kind: 'private'; title?: string }

export interface BuildSeoInput {
  kind: PageSeoKind
  site: SeoConfigInput
  /** SITE_PUBLIC_BASE_URL（协议 + 主机，可带结尾斜杠）；非法/为空时不产出绝对 URL */
  baseUrl: string
}

export interface SeoArticleInfo {
  publishedTime?: string
  modifiedTime?: string
  author?: string
  section?: string
  tags?: string[]
}

export interface PageSeo {
  pageKind: PageSeoKind['kind']
  title: string
  description?: string
  canonical?: string
  robots: string
  ogType: 'website' | 'article'
  ogTitle: string
  ogDescription?: string
  ogUrl?: string
  ogSiteName: string
  ogImage?: string
  article?: SeoArticleInfo
  twitterCard: 'summary' | 'summary_large_image'
  jsonLd: Record<string, unknown>[]
  rssUrl?: string
  verification?: { google?: string; bing?: string; baidu?: string }
}

export interface HeadMetaEntry {
  key: string
  name?: string
  property?: string
  content: string
}

export interface HeadLinkEntry {
  key: string
  rel: string
  href: string
  type?: string
  title?: string
}

export interface HeadScriptEntry {
  key: string
  type: string
  innerHTML: string
}

export interface HeadEntries {
  title: string
  meta: HeadMetaEntry[]
  link: HeadLinkEntry[]
  script: HeadScriptEntry[]
}

// ---------------------------------------------------------------- 基础工具

function clean(value: string | null | undefined): string {
  return (value ?? '').trim()
}

/**
 * 规范化规范域名：只接受 http(s) 的 origin（协议+主机，允许可选端口），拒绝路径/查询/凭据。
 * 非法或空返回空串（调用方据此省略绝对 URL，而不是产出 localhost 或相对 canonical）。
 */
export function normalizePublicBaseUrl(raw: string | null | undefined): string {
  const trimmed = (raw ?? '').trim()
  if (!trimmed) return ''
  try {
    const url = new URL(trimmed)
    if (url.protocol !== 'http:' && url.protocol !== 'https:') return ''
    if (url.username || url.password) return ''
    if (url.pathname !== '/' && url.pathname !== '') return ''
    if (url.search || url.hash) return ''
    return url.origin.replace(/\/+$/, '')
  } catch {
    return ''
  }
}

function joinUrl(baseUrl: string, path: string): string {
  if (!baseUrl) return path
  const suffix = path.startsWith('/') ? path : `/${path}`
  return `${baseUrl}${suffix}`
}

function canonicalUrl(baseUrl: string, path: string): string | undefined {
  return baseUrl ? joinUrl(baseUrl, path) : undefined
}

/** 站内媒体路径/绝对 URL → 绝对 URL；其他协议（javascript: 等）与空值忽略 */
export function resolveOgImageUrl(
  baseUrl: string,
  value: string | null | undefined,
): string | undefined {
  const raw = clean(value)
  if (!raw) return undefined
  if (/^https?:\/\//i.test(raw)) return raw
  if (raw.startsWith('/') && !raw.startsWith('//')) return baseUrl ? joinUrl(baseUrl, raw) : undefined
  return undefined
}

export function normalizePageNumber(value: unknown): number {
  const num = Number(value)
  if (!Number.isFinite(num) || num < 1) return 1
  return Math.floor(num)
}

export function normalizeSearchKeyword(value: unknown): string {
  if (Array.isArray(value)) value = value[0]
  return typeof value === 'string' ? value.trim() : ''
}

/** 取 URL 路径中的 slug 参数（单值或数组首项） */
export function routeSlugParam(value: unknown): string {
  if (Array.isArray(value)) value = value[0]
  return typeof value === 'string' ? value : ''
}

/** 只有 ISO 可解析的时间才输出到 head / JSON-LD（原样保留时区偏移） */
export function normalizeIsoDate(value: string | null | undefined): string | undefined {
  const raw = clean(value)
  if (!raw) return undefined
  return Number.isNaN(new Date(raw).getTime()) ? undefined : raw
}

/** Markdown / HTML → 纯文本（用于自动描述回退；不用于展示正文） */
export function markdownToPlainText(markdown: string): string {
  if (!markdown) return ''
  return markdown
    .replace(/```[\s\S]*?```/g, ' ')
    .replace(/~~~[\s\S]*?~~~/g, ' ')
    .replace(/`([^`\n]*)`/g, '$1')
    .replace(/!\[[^\]]*\]\([^)]*\)/g, ' ')
    .replace(/\[([^\]]*)\]\([^)]*\)/g, '$1')
    .replace(/<[^>]+>/g, ' ')
    .replace(/^\s{0,3}#{1,6}\s+/gm, '')
    .replace(/^\s{0,3}>\s?/gm, '')
    .replace(/^\s{0,3}(?:[-*+]|\d+\.)\s+/gm, '')
    .replace(/[*_~>|#]/g, ' ')
    .replace(/&(?:nbsp|amp|lt|gt|quot|#39);/g, ' ')
    .replace(/\s+/g, ' ')
    .trim()
}

/** 按 Unicode 码点截断（自动回退描述专用；显式 SEO 字段不调用） */
export function truncateText(text: string, maxChars: number): string {
  const chars = [...text]
  if (chars.length <= maxChars) return text
  return `${chars.slice(0, maxChars).join('')}…`
}

/** 文章自动描述回退：MetaDescription → 摘要 → 正文纯文本（120 字） */
export function resolvePostDescription(post: {
  metaDescription?: string | null
  summary?: string | null
  content?: string | null
}): string {
  const explicit = clean(post.metaDescription)
  if (explicit) return explicit
  const summary = clean(post.summary)
  if (summary) return summary
  return truncateText(markdownToPlainText(post.content ?? ''), AUTO_DESCRIPTION_MAX_CHARS)
}

/**
 * JSON-LD 序列化：转义 `<`/`>`/`&` 与 U+2028/U+2029，避免 `</script>` 提前闭合脚本标签，
 * 同时保持仍是合法 JSON。
 */
export function serializeJsonLd(value: unknown): string {
  return JSON.stringify(value)
    .replace(/</g, '\\u003c')
    .replace(/>/g, '\\u003e')
    .replace(/&/g, '\\u0026')
    .replace(/\u2028/g, '\\u2028')
    .replace(/\u2029/g, '\\u2029')
}

// ---------------------------------------------------------------- JSON-LD 片段

function breadcrumbList(
  baseUrl: string,
  items: ReadonlyArray<{ name: string; path: string }>,
): Record<string, unknown> {
  return {
    '@context': 'https://schema.org',
    '@type': 'BreadcrumbList',
    itemListElement: items.map((item, index) => ({
      '@type': 'ListItem',
      position: index + 1,
      name: item.name,
      item: joinUrl(baseUrl, item.path),
    })),
  }
}

function itemList(
  baseUrl: string,
  items: ReadonlyArray<{ name: string; path: string }>,
): Record<string, unknown> {
  return {
    '@context': 'https://schema.org',
    '@type': 'ItemList',
    itemListElement: items.map((item, index) => ({
      '@type': 'ListItem',
      position: index + 1,
      name: item.name,
      url: joinUrl(baseUrl, item.path),
    })),
  }
}

function websitePersonJsonLd(
  siteName: string,
  siteDescription: string,
  baseUrl: string,
  sameAs: string[],
): Record<string, unknown>[] {
  const person: Record<string, unknown> = {
    '@context': 'https://schema.org',
    '@type': 'Person',
    name: siteName,
  }
  if (sameAs.length) person.sameAs = sameAs
  const website: Record<string, unknown> = {
    '@context': 'https://schema.org',
    '@type': 'WebSite',
    name: siteName,
    url: joinUrl(baseUrl, '/'),
    description: siteDescription,
    inLanguage: 'zh-CN',
    publisher: { '@type': 'Person', name: siteName },
  }
  return [website, person]
}

function postJsonLd(
  post: PostDetailDto,
  slug: string,
  siteName: string,
  baseUrl: string,
  canonical: string | undefined,
  description: string,
  image: string | undefined,
): Record<string, unknown>[] {
  const postTitle = clean(post.title) || '文章'
  const posting: Record<string, unknown> = {
    '@context': 'https://schema.org',
    '@type': 'BlogPosting',
    headline: postTitle,
    inLanguage: 'zh-CN',
  }
  if (description) posting.description = description
  const published = normalizeIsoDate(post.publishedAt)
  const modified = normalizeIsoDate(post.updatedAt) ?? published
  if (published) posting.datePublished = published
  if (modified) posting.dateModified = modified
  const authorName = clean(post.authorName) || siteName
  // 不编造作者主页 URL：没有可靠的 author URL 就不输出 url 字段
  posting.author = { '@type': 'Person', name: authorName }
  if (image) posting.image = [image]
  if (canonical) {
    posting.mainEntityOfPage = { '@type': 'WebPage', '@id': canonical }
    posting.url = canonical
  }
  const section = clean(post.categoryName)
  if (section) posting.articleSection = section
  const keywords = post.tags
    .map((tag) => clean(tag.name))
    .filter(Boolean)
    .join(',')
  if (keywords) posting.keywords = keywords

  const crumbs: Array<{ name: string; path: string }> = [{ name: '首页', path: '/' }]
  if (post.categoryName && post.categorySlug) {
    crumbs.push({ name: post.categoryName, path: categoryPath(post.categorySlug) })
  }
  crumbs.push({ name: postTitle, path: postPath(slug) })

  return [posting, breadcrumbList(baseUrl, crumbs)]
}

function taxonomyJsonLd(
  kind: 'tag' | 'category',
  name: string,
  slug: string,
  items: readonly PostListItemDto[],
  baseUrl: string,
  canonical: string | undefined,
  description: string,
): Record<string, unknown>[] {
  const list: Record<string, unknown>[] = []
  const collectionPage: Record<string, unknown> = {
    '@context': 'https://schema.org',
    '@type': 'CollectionPage',
    name,
    description,
    inLanguage: 'zh-CN',
  }
  if (canonical) collectionPage.url = canonical
  list.push(collectionPage)
  if (items.length) {
    list.push(
      itemList(
        baseUrl,
        items.map((item) => ({
          name: item.title,
          path: postPath(item.slug),
        })),
      ),
    )
  }
  list.push(
    breadcrumbList(baseUrl, [
      { name: '首页', path: '/' },
      { name: kind === 'tag' ? '标签' : '分类', path: kind === 'tag' ? '/tags' : '/categories' },
      { name, path: kind === 'tag' ? tagPath(slug) : categoryPath(slug) },
    ]),
  )
  return list
}

function collectionJsonLd(
  detail: CollectionDetailDto,
  baseUrl: string,
  canonical: string | undefined,
  description: string,
): Record<string, unknown>[] {
  const list: Record<string, unknown>[] = []
  const collectionPage: Record<string, unknown> = {
    '@context': 'https://schema.org',
    '@type': 'CollectionPage',
    name: detail.title,
    description,
    inLanguage: 'zh-CN',
  }
  if (canonical) collectionPage.url = canonical
  list.push(collectionPage)
  if (detail.posts.length) {
    list.push(
      itemList(
        baseUrl,
        detail.posts.map((post) => ({ name: post.title, path: postPath(post.slug) })),
      ),
    )
  }
  list.push(
    breadcrumbList(baseUrl, [
      { name: '首页', path: '/' },
      { name: '专栏', path: '/collections' },
      { name: detail.title, path: `/collections/${encodeURIComponent(detail.slug)}` },
    ]),
  )
  return list
}

// ---------------------------------------------------------------- 页面 SEO 构建

export function buildPageSeo(input: BuildSeoInput): PageSeo {
  const site = input.site
  const siteName = clean(site.siteName) || SEO_FALLBACK_SITE_NAME
  const siteDescription = clean(site.siteDescription) || siteName
  const baseUrl = normalizePublicBaseUrl(input.baseUrl)
  const defaultOgImage = resolveOgImageUrl(baseUrl, site.siteDefaultOgImage)
  const rssUrl = baseUrl ? joinUrl(baseUrl, '/rss.xml') : undefined
  const verification = {
    google: clean(site.siteVerificationGoogle) || undefined,
    bing: clean(site.siteVerificationBing) || undefined,
    baidu: clean(site.siteVerificationBaidu) || undefined,
  }
  const socialLinks = (site.socialLinks ?? [])
    .filter((link) => link.isVisible !== false && /^https?:\/\//i.test(clean(link.url)))
    .map((link) => clean(link.url))
  const sameAs = [...new Set(socialLinks)]

  const common = (seo: Omit<PageSeo, 'ogTitle' | 'ogSiteName' | 'twitterCard' | 'verification'>) => {
    const result: PageSeo = {
      ...seo,
      ogTitle: seo.title,
      ogSiteName: siteName,
      twitterCard: seo.ogImage ? 'summary_large_image' : 'summary',
    }
    if (seo.pageKind !== 'private' && seo.pageKind !== 'error') {
      result.verification = verification
    }
    return result
  }

  const kind = input.kind
  switch (kind.kind) {
    case 'home': {
      const page = normalizePageNumber(kind.page)
      const path = homePagePath(page)
      const canonical = canonicalUrl(baseUrl, path)
      const jsonLd = websitePersonJsonLd(siteName, siteDescription, baseUrl, sameAs)
      return common({
        pageKind: 'home',
        title: siteName,
        description: siteDescription,
        canonical,
        robots: ROBOTS_INDEX,
        ogType: 'website',
        ogDescription: siteDescription,
        ogUrl: canonical,
        ogImage: defaultOgImage,
        jsonLd,
        rssUrl,
      })
    }

    case 'post': {
      const post = kind.post
      const slug = clean(post.slug) || clean(kind.routeSlug)
      const path = slug ? postPath(slug) : ''
      const canonical = path ? canonicalUrl(baseUrl, path) : undefined
      const pageTitle = clean(post.seoTitle) || clean(post.title) || '文章'
      const title = formatDocumentTitle(pageTitle, siteName)
      const description = resolvePostDescription(post) || siteDescription
      const image =
        resolveOgImageUrl(baseUrl, post.ogImage) ||
        resolveOgImageUrl(baseUrl, post.coverImage) ||
        defaultOgImage
      const jsonLd = postJsonLd(post, slug, siteName, baseUrl, canonical, description, image)
      const tags = post.tags.map((tag) => clean(tag.name)).filter(Boolean)
      return common({
        pageKind: 'post',
        title,
        description,
        canonical,
        robots: ROBOTS_INDEX,
        ogType: 'article',
        ogDescription: description,
        ogUrl: canonical,
        ogImage: image,
        article: {
          publishedTime: normalizeIsoDate(post.publishedAt),
          modifiedTime: normalizeIsoDate(post.updatedAt) ?? normalizeIsoDate(post.publishedAt),
          author: clean(post.authorName) || undefined,
          section: clean(post.categoryName) || undefined,
          tags: tags.length ? tags : undefined,
        },
        jsonLd,
        rssUrl,
      })
    }

    case 'post-list': {
      const page = normalizePageNumber(kind.page)
      const keyword = clean(kind.keyword)
      const path = postListPath({ keyword: keyword || undefined, page })
      const canonical = canonicalUrl(baseUrl, path)
      const items = kind.items ?? []
      if (keyword) {
        return common({
          pageKind: 'post-list',
          title: formatDocumentTitle(`搜索：${keyword}`, siteName),
          canonical,
          robots: ROBOTS_NOINDEX_FOLLOW,
          ogType: 'website',
          ogUrl: canonical,
          ogImage: defaultOgImage,
          jsonLd: [],
        })
      }
      const jsonLd: Record<string, unknown>[] = []
      const collectionPage: Record<string, unknown> = {
        '@context': 'https://schema.org',
        '@type': 'CollectionPage',
        name: '文章列表',
        description: siteDescription,
        inLanguage: 'zh-CN',
      }
      if (canonical) collectionPage.url = canonical
      jsonLd.push(collectionPage)
      if (items.length) {
        jsonLd.push(
          itemList(
            baseUrl,
            items.map((item) => ({ name: item.title, path: postPath(item.slug) })),
          ),
        )
      }
      return common({
        pageKind: 'post-list',
        title: formatDocumentTitle('文章列表', siteName),
        description: siteDescription,
        canonical,
        robots: ROBOTS_INDEX,
        ogType: 'website',
        ogDescription: siteDescription,
        ogUrl: canonical,
        ogImage: defaultOgImage,
        jsonLd,
        rssUrl,
      })
    }

    case 'tags':
    case 'categories': {
      const isTag = kind.kind === 'tags'
      const title = formatDocumentTitle(isTag ? '标签' : '分类', siteName)
      const path = isTag ? '/tags' : '/categories'
      const canonical = canonicalUrl(baseUrl, path)
      const hasContent = kind.count > 0
      return common({
        pageKind: kind.kind,
        title,
        description: siteDescription,
        canonical,
        robots: hasContent ? ROBOTS_INDEX : ROBOTS_NOINDEX_FOLLOW,
        ogType: 'website',
        ogDescription: siteDescription,
        ogUrl: canonical,
        ogImage: defaultOgImage,
        jsonLd: [],
        rssUrl: hasContent ? rssUrl : undefined,
      })
    }

    case 'tag':
    case 'category': {
      const isTag = kind.kind === 'tag'
      const kindLabel = isTag ? '标签' : '分类'
      const page = normalizePageNumber(kind.page)
      const basePath = isTag ? tagPath(kind.slug) : categoryPath(kind.slug)
      const path = taxonomyPagePath(basePath, page)
      const canonical = canonicalUrl(baseUrl, path)
      const name = clean(kind.name) || kindLabel
      const hasContent = kind.total > 0
      const description = hasContent
        ? `${siteName} 的${kindLabel}「${name}」下的全部文章，共 ${kind.total} 篇。`
        : `${siteName} 的${kindLabel}「${name}」下暂时没有文章。`
      const items = kind.items ?? []
      return common({
        pageKind: kind.kind,
        title: formatDocumentTitle(name, siteName),
        description,
        canonical,
        robots: hasContent ? ROBOTS_INDEX : ROBOTS_NOINDEX_FOLLOW,
        ogType: 'website',
        ogDescription: description,
        ogUrl: canonical,
        ogImage: defaultOgImage,
        jsonLd: taxonomyJsonLd(
          kind.kind,
          name,
          kind.slug,
          items,
          baseUrl,
          canonical,
          description,
        ),
        rssUrl: hasContent ? rssUrl : undefined,
      })
    }

    case 'archive': {
      const canonical = canonicalUrl(baseUrl, '/archive')
      return common({
        pageKind: 'archive',
        title: formatDocumentTitle('归档', siteName),
        description: siteDescription,
        canonical,
        robots: ROBOTS_INDEX,
        ogType: 'website',
        ogDescription: siteDescription,
        ogUrl: canonical,
        ogImage: defaultOgImage,
        jsonLd: [
          {
            '@context': 'https://schema.org',
            '@type': 'CollectionPage',
            name: '归档',
            description: siteDescription,
            inLanguage: 'zh-CN',
            ...(canonical ? { url: canonical } : {}),
          },
        ],
        rssUrl,
      })
    }

    case 'collections': {
      const canonical = canonicalUrl(baseUrl, '/collections')
      const jsonLd: Record<string, unknown>[] = []
      const page: Record<string, unknown> = {
        '@context': 'https://schema.org',
        '@type': 'CollectionPage',
        name: '专栏',
        description: siteDescription,
        inLanguage: 'zh-CN',
      }
      if (canonical) page.url = canonical
      jsonLd.push(page)
      if (kind.collections?.length) {
        jsonLd.push(
          itemList(
            baseUrl,
            kind.collections.map((item) => ({
              name: item.title,
              path: `/collections/${encodeURIComponent(item.slug)}`,
            })),
          ),
        )
      }
      return common({
        pageKind: 'collections',
        title: formatDocumentTitle('专栏', siteName),
        description: siteDescription,
        canonical,
        robots: ROBOTS_INDEX,
        ogType: 'website',
        ogDescription: siteDescription,
        ogUrl: canonical,
        ogImage: defaultOgImage,
        jsonLd,
        rssUrl,
      })
    }

    case 'collection': {
      const detail = kind.detail
      const path = `/collections/${encodeURIComponent(detail.slug)}`
      const canonical = canonicalUrl(baseUrl, path)
      const description = clean(detail.description) || siteDescription
      const image = resolveOgImageUrl(baseUrl, detail.coverImage) || defaultOgImage
      return common({
        pageKind: 'collection',
        title: formatDocumentTitle(detail.title, siteName),
        description,
        canonical,
        robots: ROBOTS_INDEX,
        ogType: 'website',
        ogDescription: description,
        ogUrl: canonical,
        ogImage: image,
        jsonLd: collectionJsonLd(detail, baseUrl, canonical, description),
        rssUrl,
      })
    }

    case 'privacy': {
      const canonical = canonicalUrl(baseUrl, '/privacy')
      return common({
        pageKind: 'privacy',
        title: formatDocumentTitle('隐私与统计', siteName),
        description: siteDescription,
        canonical,
        robots: ROBOTS_INDEX,
        ogType: 'website',
        ogDescription: siteDescription,
        ogUrl: canonical,
        ogImage: defaultOgImage,
        jsonLd: [],
        rssUrl,
      })
    }

    case 'not-found':
      return common({
        pageKind: 'not-found',
        title: formatDocumentTitle('页面不存在', siteName),
        robots: ROBOTS_NOINDEX,
        ogType: 'website',
        ogImage: defaultOgImage,
        jsonLd: [],
      })

    case 'error':
      return common({
        pageKind: 'error',
        title: formatDocumentTitle('加载失败', siteName),
        robots: ROBOTS_PRIVATE,
        ogType: 'website',
        jsonLd: [],
      })

    case 'private':
      return common({
        pageKind: 'private',
        title: formatDocumentTitle(clean(kind.title), siteName),
        robots: ROBOTS_PRIVATE,
        ogType: 'website',
        jsonLd: [],
      })
  }
}

/** 把 PageSeo 转成 @unhead/vue 的 head 输入（title/meta/link/script） */
export function buildHeadEntries(seo: PageSeo): HeadEntries {
  const meta: HeadMetaEntry[] = []
  if (seo.description) {
    meta.push({ key: 'description', name: 'description', content: seo.description })
  }
  meta.push({ key: 'robots', name: 'robots', content: seo.robots })
  meta.push({ key: 'og:type', property: 'og:type', content: seo.ogType })
  meta.push({ key: 'og:title', property: 'og:title', content: seo.ogTitle })
  if (seo.ogDescription) {
    meta.push({ key: 'og:description', property: 'og:description', content: seo.ogDescription })
  }
  if (seo.ogUrl) {
    meta.push({ key: 'og:url', property: 'og:url', content: seo.ogUrl })
  }
  meta.push({ key: 'og:site_name', property: 'og:site_name', content: seo.ogSiteName })
  if (seo.ogImage) {
    meta.push({ key: 'og:image', property: 'og:image', content: seo.ogImage })
  }
  meta.push({ key: 'twitter:card', name: 'twitter:card', content: seo.twitterCard })
  meta.push({ key: 'twitter:title', name: 'twitter:title', content: seo.ogTitle })
  if (seo.ogDescription) {
    meta.push({
      key: 'twitter:description',
      name: 'twitter:description',
      content: seo.ogDescription,
    })
  }
  if (seo.ogImage) {
    meta.push({ key: 'twitter:image', name: 'twitter:image', content: seo.ogImage })
  }

  if (seo.article) {
    const { publishedTime, modifiedTime, author, section, tags } = seo.article
    if (publishedTime) {
      meta.push({
        key: 'article:published_time',
        property: 'article:published_time',
        content: publishedTime,
      })
    }
    if (modifiedTime) {
      meta.push({
        key: 'article:modified_time',
        property: 'article:modified_time',
        content: modifiedTime,
      })
    }
    if (author) {
      meta.push({ key: 'article:author', property: 'article:author', content: author })
    }
    if (section) {
      meta.push({ key: 'article:section', property: 'article:section', content: section })
    }
    tags?.forEach((tag, index) => {
      meta.push({
        key: `article:tag:${index}`,
        property: 'article:tag',
        content: tag,
      })
    })
  }

  if (seo.verification?.google) {
    meta.push({
      key: 'google-site-verification',
      name: 'google-site-verification',
      content: seo.verification.google,
    })
  }
  if (seo.verification?.bing) {
    meta.push({
      key: 'msvalidate.01',
      name: 'msvalidate.01',
      content: seo.verification.bing,
    })
  }
  if (seo.verification?.baidu) {
    meta.push({
      key: 'baidu-site-verification',
      name: 'baidu-site-verification',
      content: seo.verification.baidu,
    })
  }

  const link: HeadLinkEntry[] = []
  if (seo.canonical) {
    link.push({ key: 'canonical', rel: 'canonical', href: seo.canonical })
  }
  if (seo.rssUrl) {
    link.push({
      key: 'rss',
      rel: 'alternate',
      type: 'application/rss+xml',
      title: `${seo.ogSiteName} RSS`,
      href: seo.rssUrl,
    })
  }

  const script: HeadScriptEntry[] = seo.jsonLd.map((entry, index) => ({
    key: `json-ld-${index}`,
    type: 'application/ld+json',
    innerHTML: serializeJsonLd(entry),
  }))

  return { title: seo.title, meta, link, script }
}
