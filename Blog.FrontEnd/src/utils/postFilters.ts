/**
 * 文章管理列表筛选的纯逻辑：把界面筛选状态转换成 `GET /api/posts` 的查询参数。
 *
 * 视图只负责绑定控件与发请求，参数语义集中在这里，便于单测守住：
 *   - 表单里的空字符串代表「全部」→ 查询参数必须省略（不能发 `categoryId=` 这类空值）
 *   - 发布状态：'' = 不按状态筛（不传 published）；'published' → true；'draft' → false
 *   - 关键词做 trim 后为空同样省略
 */

/** 文章管理筛选表单状态（字符串空值代表「全部」，方便直接 v-model 到 select） */
export interface PostListFilterState {
  /** 已应用的关键词（输入框里尚未防抖提交的值由视图单独维护） */
  keyword: string
  /** '' = 全部；'published' = 已发布；'draft' = 草稿 */
  status: '' | 'published' | 'draft'
  categoryId: string
  tagId: string
  collectionId: string
  authorId: string
}

/** 与 `PostQuery` 兼容的查询参数子集（只含本页用到的筛选维度） */
export interface PostListQuery {
  page: number
  pageSize: number
  keyword?: string
  published?: boolean
  categoryId?: string
  tagId?: string
  collectionId?: string
  authorId?: string
}

export interface PostListPagination {
  page: number
  pageSize: number
}

/** 新建一份「全部为未筛选」的状态（每次返回新对象，避免重置时共享引用） */
export function createPostListFilters(): PostListFilterState {
  return {
    keyword: '',
    status: '',
    categoryId: '',
    tagId: '',
    collectionId: '',
    authorId: '',
  }
}

/** 空字符串（全部）→ undefined；其余做 trim 后返回 */
function optional(value: string): string | undefined {
  const trimmed = typeof value === 'string' ? value.trim() : ''
  return trimmed === '' ? undefined : trimmed
}

/** 发布状态 → 后端 `published` 参数；'' 或未知值 → undefined（不按状态筛） */
export function statusToPublished(status: PostListFilterState['status']): boolean | undefined {
  if (status === 'published') return true
  if (status === 'draft') return false
  return undefined
}

/** 按当前筛选状态构造文章列表查询参数（空筛选只返回分页参数） */
export function buildPostListQuery(
  filters: PostListFilterState,
  pagination: PostListPagination,
): PostListQuery {
  const query: PostListQuery = {
    page: pagination.page,
    pageSize: pagination.pageSize,
  }

  const keyword = optional(filters.keyword)
  if (keyword !== undefined) query.keyword = keyword

  const published = statusToPublished(filters.status)
  if (published !== undefined) query.published = published

  const categoryId = optional(filters.categoryId)
  if (categoryId !== undefined) query.categoryId = categoryId

  const tagId = optional(filters.tagId)
  if (tagId !== undefined) query.tagId = tagId

  const collectionId = optional(filters.collectionId)
  if (collectionId !== undefined) query.collectionId = collectionId

  const authorId = optional(filters.authorId)
  if (authorId !== undefined) query.authorId = authorId

  return query
}

/** 当前是否应用了至少一项筛选（空字符串/纯空白不算） */
export function hasActivePostFilters(filters: PostListFilterState): boolean {
  return (
    optional(filters.keyword) !== undefined ||
    statusToPublished(filters.status) !== undefined ||
    optional(filters.categoryId) !== undefined ||
    optional(filters.tagId) !== undefined ||
    optional(filters.collectionId) !== undefined ||
    optional(filters.authorId) !== undefined
  )
}
