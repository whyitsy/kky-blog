import type {
  ArchiveGroupDto,
  CategoryDto,
  CollectionDetailPagedDto,
  CollectionDto,
  PagedResult,
  PostDetailDto,
  PostListItemDto,
  TagDto,
} from '../types/index.ts'

/** 路由数据加载结果：200 页面数据 / 404 不存在 / 5xx 上游或渲染失败 */
export interface RouteDataEntry {
  status: 'ok' | 'not-found' | 'error'
  data?: unknown
}

/** 各公开页的数据形状（存入 page-data store 并序列化给客户端 hydrate） */
export interface HomeRouteData {
  result: PagedResult<PostListItemDto>
  tags: TagDto[]
  collections: CollectionDto[]
}

export interface PostDetailRouteData {
  post: PostDetailDto
}

export interface PostListRouteData {
  result: PagedResult<PostListItemDto>
}

export interface TagsRouteData {
  tags: TagDto[]
}

export interface CategoriesRouteData {
  categories: CategoryDto[]
}

export interface TaxonomyRouteData {
  kind: 'tag' | 'category'
  taxonomy: CategoryDto | TagDto
  result: PagedResult<PostListItemDto>
}

export interface ArchiveRouteData {
  /** 首屏已加载的月份组（page 1，最多 pageSize 个月份组） */
  groups: ArchiveGroupDto[]
  /** 全部已发布文章数（不是已加载文章数） */
  totalPosts: number
  totalGroups: number
  page: number
  pageSize: number
  hasMore: boolean
}

export interface CollectionsRouteData {
  result: PagedResult<CollectionDto>
}

export interface CollectionDetailRouteData {
  detail: CollectionDetailPagedDto
}

/** 公开路由名（与 router/index.ts 中 DefaultLayout 下的路由一一对应） */
export const PUBLIC_ROUTE_NAMES = [
  'home',
  'post-detail',
  'tags',
  'tag-detail',
  'categories',
  'category-detail',
  'archive',
  'post-list',
  'collections',
  'collection-detail',
  'privacy',
  'not-found',
] as const

export type PublicRouteName = (typeof PUBLIC_ROUTE_NAMES)[number]

export function isPublicRouteName(name: unknown): name is PublicRouteName {
  return typeof name === 'string' && (PUBLIC_ROUTE_NAMES as readonly string[]).includes(name)
}
