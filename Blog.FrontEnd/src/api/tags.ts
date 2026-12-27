import { del, get, post, put } from './http'
import type { TagDto } from '@/types'

export function getTags(): Promise<TagDto[]> {
  return get<TagDto[]>('/api/tags')
}

/** 按 slug 取标签（公开只读；不存在/非法 slug 返回 404） */
export function getTagBySlug(slug: string): Promise<TagDto> {
  return get<TagDto>(`/api/tags/by-slug/${encodeURIComponent(slug)}`)
}

/** 新建标签；slug 留空由后端自动生成（DeepSeek → 确定性 fallback） */
export function createTag(name: string, slug?: string): Promise<TagDto> {
  return post<TagDto>('/api/tags', { name, slug: slug?.trim() || null })
}

/** 更新标签；slug 留空保留原 slug（不会自动改写已有地址） */
export function updateTag(
  id: string,
  name: string,
  version: number,
  slug?: string,
): Promise<TagDto> {
  return put<TagDto>(`/api/tags/${id}`, {
    name,
    version,
    slug: slug?.trim() || null,
  })
}

export function deleteTag(id: string, version: number): Promise<null> {
  return del<null>(`/api/tags/${id}?version=${version}`)
}
