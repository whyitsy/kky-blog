import { del, get, post, put } from './http'
import type {
  ArchiveGroupDto,
  ArchivePageDto,
  CategoryDto,
  PagedResult,
  PostDetailDto,
  PostListItemDto,
  PostPayload,
  PostQuery,
  TagDto,
} from '@/types'

export function getPosts(query: PostQuery): Promise<PagedResult<PostListItemDto>> {
  return get('/api/posts', {
    page: query.page ?? 1,
    pageSize: query.pageSize ?? 12,
    categoryId: query.categoryId,
    tagId: query.tagId,
    collectionId: query.collectionId,
    authorId: query.authorId,
    keyword: query.keyword,
    published: query.published,
    includeUnpublished: query.includeUnpublished,
    mine: query.mine,
  })
}

/**
 * 按 id 取文章详情（**只读、不计数**）。公开文章页已改用按 slug 的 getPostBySlug；
 * 按 id 版本保留给内部/兼容调用。ViewCount 由服务端事件周期物化，GET 不再自增。
 */
export function getPostDetail(id: string): Promise<PostDetailDto> {
  return get(`/api/posts/${id}`)
}

/**
 * 按 slug 取公开文章详情（**只读、不计数**；草稿/未发布/不存在统一 404）。
 * 公开文章页 `/post/{slug}` 使用它；旧按 id 的公开详情仅保留给后台/内部。
 */
export function getPostBySlug(slug: string): Promise<PostDetailDto> {
  return get(`/api/posts/by-slug/${encodeURIComponent(slug)}`)
}

/**
 * 只读详情（与 getPostDetail 一致，同样不计数），供管理端/编辑器取数据（含 version）用。
 * 需要登录，未发布文章受草稿权限保护。
 */
export function getPostDetailReadonly(id: string): Promise<PostDetailDto> {
  return get(`/api/posts/${id}/readonly`)
}

export function searchPosts(keyword: string, page = 1, pageSize = 12): Promise<PagedResult<PostListItemDto>> {
  return get('/api/posts/search', { keyword, page, pageSize })
}

export function getArchives(): Promise<ArchiveGroupDto[]> {
  return get('/api/posts/archives')
}

/**
 * 归档分页（公开页 `/archive` 使用）：一页 = 若干个月份组，按年份/月份降序，只含已发布文章。
 * pageSize 默认 6、最大 24；`hasMore` 表示是否还有更早的归档未加载。
 */
export function getArchivesPaged(
  params: { page?: number; pageSize?: number } = {},
): Promise<ArchivePageDto> {
  return get<ArchivePageDto>('/api/posts/archives/paged', {
    page: params.page,
    pageSize: params.pageSize,
  })
}

// ---- 管理端 CRUD ----

/** 新建文章 */
export function createPost(payload: PostPayload): Promise<PostDetailDto> {
  return post<PostDetailDto>('/api/posts', {
    title: payload.title,
    content: payload.content,
    // 摘要留空时后端自动取正文前 50 字（作者填写则以填写为准）
    summary: payload.summary || null,
    coverImage: payload.coverImage || '',
    categoryId: payload.categoryId,
    tagIds: payload.tagIds,
    collectionIds: payload.collectionIds ?? [],
    authorId: null,
    publish: payload.publish ?? true,
    slug: payload.slug?.trim() || null,
    seoTitle: payload.seoTitle?.trim() || null,
    metaDescription: payload.metaDescription?.trim() || null,
    ogImage: payload.ogImage?.trim() || null,
  })
}

/** 更新文章（必须带回服务端下发的 version，乐观锁） */
export function updatePost(id: string, payload: PostPayload): Promise<PostDetailDto> {
  if (payload.version == null) throw new Error('更新文章必须携带版本号')
  return put<PostDetailDto>(`/api/posts/${id}`, {
    title: payload.title,
    content: payload.content,
    summary: payload.summary || null,
    coverImage: payload.coverImage || '',
    categoryId: payload.categoryId,
    tagIds: payload.tagIds,
    collectionIds: payload.collectionIds ?? [],
    version: payload.version,
    // slug：空白表示保留原 slug（不自动改写已有地址）
    slug: payload.slug?.trim() || null,
    // SEO 字段：undefined 不发送语义以保留原值；传空字符串才是清空。
    // 这里显式区分 null（保留）与 ''（清空），避免旧调用把已有 SEO 清掉。
    seoTitle: payload.seoTitle === undefined ? null : payload.seoTitle.trim(),
    metaDescription: payload.metaDescription === undefined ? null : payload.metaDescription.trim(),
    ogImage: payload.ogImage === undefined ? null : payload.ogImage.trim(),
  })
}

/** 发布 / 下架（query 参数：version, publish） */
export function publishPost(id: string, version: number, publish: boolean): Promise<PostDetailDto> {
  return post<PostDetailDto>(`/api/posts/${id}/publish?version=${version}&publish=${publish}`)
}

/** 软删除（必须携带版本号） */
export function deletePost(id: string, version: number): Promise<null> {
  return del<null>(`/api/posts/${id}?version=${version}`)
}

export type { TagDto, CategoryDto }
