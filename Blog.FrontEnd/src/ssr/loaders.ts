/**
 * 公开路由数据加载器（SSR 与浏览器站内导航共用）。
 *
 * 只调用只读公开 API：文章详情走 `GET /api/posts/by-slug/{slug}`（不计数、不写分析事件），
 * 绝不用会计数的 `GET /api/posts/{id}`；不读用户 token。
 *
 * 返回 `{ status }` 而不是抛异常：
 *   · not-found：后端明确 404（草稿/已删/不存在/旧 GUID/旧 slug 统一 404）；
 *   · error：网络异常、超时、5xx、429 等上游失败 —— SSR 会转换成 5xx（不伪造空壳 200）。
 */
import type { RouteLocationNormalized } from 'vue-router'
import { getPostBySlug, getPosts, getArchivesPaged, searchPosts } from '@/api/posts'
import { getCategories, getCategoryBySlug } from '@/api/categories'
import { getTags, getTagBySlug } from '@/api/tags'
import { getCollectionsPaged, getCollectionPaged } from '@/api/collections'
import { isNotFoundError } from '@/api/http'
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
} from './types.ts'
import { isLegacyFilterQuery, normalizeKeywordQuery, normalizePageQuery } from './routeKeys.ts'

const PAGE_SIZE = 12
/** 归档一页 = 6 个月份组（首屏只加载第一页，其余由客户端视口懒加载） */
const ARCHIVE_PAGE_SIZE = 6
/** 首页侧栏精选专栏数 */
const HOME_COLLECTIONS_SIZE = 3

function errorEntry(error: unknown, label: string): RouteDataEntry {
  console.error(`[ssr-data] 加载${label}失败：`, error instanceof Error ? error.message : error)
  return { status: 'error' }
}

/** 路由名 → 数据加载器 */
export async function loadRouteData(route: RouteLocationNormalized): Promise<RouteDataEntry> {
  const name = typeof route.name === 'string' ? route.name : ''

  switch (name) {
    case 'home': {
      const page = normalizePageQuery(route.query.page)
      try {
        const [result, tags, collectionsPaged] = await Promise.all([
          getPosts({ page, pageSize: PAGE_SIZE }),
          // 侧栏是增强内容：失败时降级为空列表，不拖垮主内容；主列表失败则整页 5xx
          getTags().catch(() => []),
          // 侧栏只取前 3 个已发布专栏（排序由分页接口保证），不再拉全量
          getCollectionsPaged({ page: 1, pageSize: HOME_COLLECTIONS_SIZE }).catch(() => null),
        ])
        const data: HomeRouteData = {
          result,
          tags: [...tags].sort((a, b) => b.postCount - a.postCount).slice(0, 10),
          collections: collectionsPaged?.items.slice(0, HOME_COLLECTIONS_SIZE) ?? [],
        }
        return { status: 'ok', data }
      } catch (error) {
        return errorEntry(error, '首页')
      }
    }

    case 'post-detail': {
      const slug = typeof route.params.slug === 'string' ? route.params.slug : ''
      if (!slug) return { status: 'not-found' }
      try {
        const post = await getPostBySlug(slug)
        const data: PostDetailRouteData = { post }
        return { status: 'ok', data }
      } catch (error) {
        if (isNotFoundError(error)) return { status: 'not-found' }
        return errorEntry(error, '文章')
      }
    }

    case 'post-list': {
      // 旧筛选 query 按 404 处理（路由守卫会先改写为 not-found；这里再兜底一次）
      if (isLegacyFilterQuery(route)) return { status: 'not-found' }
      const page = normalizePageQuery(route.query.page)
      const keyword = normalizeKeywordQuery(route.query.keyword)
      try {
        const result = keyword
          ? await searchPosts(keyword, page, PAGE_SIZE)
          : await getPosts({ page, pageSize: PAGE_SIZE })
        const data: PostListRouteData = { result }
        return { status: 'ok', data }
      } catch (error) {
        return errorEntry(error, '文章列表')
      }
    }

    case 'tags': {
      try {
        const tags = await getTags()
        const data: TagsRouteData = { tags }
        return { status: 'ok', data }
      } catch (error) {
        return errorEntry(error, '标签墙')
      }
    }

    case 'categories': {
      try {
        const categories = await getCategories()
        const data: CategoriesRouteData = { categories }
        return { status: 'ok', data }
      } catch (error) {
        return errorEntry(error, '分类墙')
      }
    }

    case 'tag-detail':
    case 'category-detail': {
      const kind = name === 'tag-detail' ? 'tag' : 'category'
      const slug = typeof route.params.slug === 'string' ? route.params.slug : ''
      if (!slug) return { status: 'not-found' }
      try {
        const taxonomy = kind === 'tag' ? await getTagBySlug(slug) : await getCategoryBySlug(slug)
        const page = normalizePageQuery(route.query.page)
        const result = await getPosts({
          page,
          pageSize: PAGE_SIZE,
          ...(kind === 'tag' ? { tagId: taxonomy.id } : { categoryId: taxonomy.id }),
        })
        const data: TaxonomyRouteData = { kind, taxonomy, result }
        return { status: 'ok', data }
      } catch (error) {
        if (isNotFoundError(error)) return { status: 'not-found' }
        return errorEntry(error, kind === 'tag' ? '标签详情' : '分类详情')
      }
    }

    case 'archive': {
      try {
        // SSR/首屏只请求第一页月份组，后续页由客户端在归档页视口懒加载
        const archive = await getArchivesPaged({ page: 1, pageSize: ARCHIVE_PAGE_SIZE })
        const data: ArchiveRouteData = {
          groups: archive.groups,
          totalPosts: archive.totalPosts,
          totalGroups: archive.totalGroups,
          page: archive.page,
          pageSize: archive.pageSize,
          hasMore: archive.hasMore,
        }
        return { status: 'ok', data }
      } catch (error) {
        return errorEntry(error, '归档')
      }
    }

    case 'collections': {
      const page = normalizePageQuery(route.query.page)
      try {
        const result = await getCollectionsPaged({ page, pageSize: PAGE_SIZE })
        const data: CollectionsRouteData = { result }
        return { status: 'ok', data }
      } catch (error) {
        return errorEntry(error, '专栏列表')
      }
    }

    case 'collection-detail': {
      const slug = typeof route.params.slug === 'string' ? route.params.slug : ''
      if (!slug) return { status: 'not-found' }
      const page = normalizePageQuery(route.query.page)
      try {
        const detail = await getCollectionPaged(slug, { page, pageSize: PAGE_SIZE })
        const data: CollectionDetailRouteData = { detail }
        return { status: 'ok', data }
      } catch (error) {
        if (isNotFoundError(error)) return { status: 'not-found' }
        return errorEntry(error, '专栏详情')
      }
    }

    case 'privacy':
      return { status: 'ok', data: null }

    case 'not-found':
      return { status: 'not-found' }

    default:
      // 非公开路由（后台/登录/作者区）不经过公开数据加载器；SSR 服务端不会渲染这些路由
      return { status: 'ok', data: null }
  }
}
