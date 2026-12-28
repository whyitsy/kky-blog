/**
 * 把「当前路由 + 已预取数据 + 站点配置 + 规范域名」解析成页面 SEO。
 * App.vue 的 head 管理器与 SSR 入口共用同一份逻辑，保证服务端 head 与客户端 hydrate 完全一致。
 */
import type {
  ArchiveRouteData,
  CategoriesRouteData,
  CollectionDetailRouteData,
  CollectionsRouteData,
  HomeRouteData,
  PostDetailRouteData,
  PostListRouteData,
  RouteDataEntry,
  TagsRouteData,
  TaxonomyRouteData,
} from '../ssr/types.ts'
import { routeDataKey } from '../ssr/routeKeys.ts'
import type { SiteConfigDto, SocialLinkDto } from '../types/index.ts'
import {
  buildPageSeo,
  normalizePageNumber,
  normalizeSearchKeyword,
  routeSlugParam,
  type PageSeo,
  type PageSeoKind,
  type SeoConfigInput,
} from './meta.ts'

export interface CurrentSeoRoute {
  name?: unknown
  meta: { public?: boolean; title?: string }
  params: Record<string, unknown>
  query: Record<string, unknown>
}

export interface CurrentSeoInput {
  route: CurrentSeoRoute
  site: {
    config: SiteConfigDto | null
    socialLinks: ReadonlyArray<SocialLinkDto>
  }
  entries: Record<string, RouteDataEntry>
  publicBaseUrl: string
  /** 站点配置不可用时的构建期兜底站点名 */
  defaultSiteName: string
}

function dataOf<T>(entry: RouteDataEntry | undefined): T | null {
  return entry?.status === 'ok' ? ((entry.data ?? null) as T | null) : null
}

/** 解析当前路由的 PageSeoKind（纯数据，不触碰 DOM/环境） */
export function resolvePageSeoKind(
  route: CurrentSeoRoute,
  entries: Record<string, RouteDataEntry>,
): PageSeoKind {
  if (route.meta.public !== true) {
    return { kind: 'private', title: route.meta.title }
  }

  const key = routeDataKey({
    name: route.name as never,
    params: route.params as never,
    query: route.query as never,
  })
  const entry = entries[key]

  if (entry?.status === 'error') return { kind: 'error' }
  if (route.name === 'not-found' || entry?.status === 'not-found') return { kind: 'not-found' }

  const name = typeof route.name === 'string' ? route.name : ''
  switch (name) {
    case 'home': {
      const data = dataOf<HomeRouteData>(entry)
      return {
        kind: 'home',
        page: normalizePageNumber(route.query.page),
        posts: data?.result.items,
      }
    }
    case 'post-detail': {
      const data = dataOf<PostDetailRouteData>(entry)
      if (!data?.post) return { kind: 'not-found' }
      return { kind: 'post', post: data.post, routeSlug: routeSlugParam(route.params.slug) }
    }
    case 'post-list': {
      const data = dataOf<PostListRouteData>(entry)
      return {
        kind: 'post-list',
        page: normalizePageNumber(route.query.page),
        keyword: normalizeSearchKeyword(route.query.keyword),
        items: data?.result.items,
      }
    }
    case 'tags': {
      const data = dataOf<TagsRouteData>(entry)
      return { kind: 'tags', count: data?.tags.length ?? 0 }
    }
    case 'categories': {
      const data = dataOf<CategoriesRouteData>(entry)
      return { kind: 'categories', count: data?.categories.length ?? 0 }
    }
    case 'tag-detail':
    case 'category-detail': {
      const data = dataOf<TaxonomyRouteData>(entry)
      if (!data) return { kind: 'not-found' }
      return {
        kind: data.kind === 'tag' ? 'tag' : 'category',
        name: data.taxonomy.name,
        slug: data.taxonomy.slug || routeSlugParam(route.params.slug),
        page: normalizePageNumber(route.query.page),
        total: data.result.total,
        items: data.result.items,
      }
    }
    case 'archive': {
      const data = dataOf<ArchiveRouteData>(entry)
      return { kind: 'archive', count: data?.totalPosts ?? 0 }
    }
    case 'collections': {
      const data = dataOf<CollectionsRouteData>(entry)
      return {
        kind: 'collections',
        count: data?.result.total ?? 0,
        collections: data?.result.items.map((item) => ({ title: item.title, slug: item.slug })),
      }
    }
    case 'collection-detail': {
      const data = dataOf<CollectionDetailRouteData>(entry)
      if (!data?.detail) return { kind: 'not-found' }
      // SEO 沿用现有 CollectionDetailDto 形状：当前页文章用于 ItemList
      return {
        kind: 'collection',
        detail: { ...data.detail.collection, posts: data.detail.posts.items },
      }
    }
    case 'privacy':
      return { kind: 'privacy' }
    default:
      return { kind: 'not-found' }
  }
}

export function resolveCurrentSeo(input: CurrentSeoInput): PageSeo {
  const config = input.site.config
  const site: SeoConfigInput = {
    siteName: (config?.siteName || input.defaultSiteName || '').trim(),
    siteDescription: config?.siteDescription,
    siteDefaultOgImage: config?.siteDefaultOgImage,
    siteVerificationGoogle: config?.siteVerificationGoogle,
    siteVerificationBing: config?.siteVerificationBing,
    siteVerificationBaidu: config?.siteVerificationBaidu,
    socialLinks: input.site.socialLinks,
  }
  return buildPageSeo({
    kind: resolvePageSeoKind(input.route, input.entries),
    site,
    baseUrl: input.publicBaseUrl,
  })
}
