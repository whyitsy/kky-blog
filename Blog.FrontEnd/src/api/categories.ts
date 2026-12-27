import { del, get, post, put } from './http'
import type { CategoryDto } from '@/types'

export function getCategories(): Promise<CategoryDto[]> {
  return get<CategoryDto[]>('/api/categories')
}

/** 按 slug 取分类（公开只读；不存在/非法 slug 返回 404） */
export function getCategoryBySlug(slug: string): Promise<CategoryDto> {
  return get<CategoryDto>(`/api/categories/by-slug/${encodeURIComponent(slug)}`)
}

/** 新建分类；slug 留空由后端自动生成（DeepSeek → 确定性 fallback） */
export function createCategory(name: string, slug?: string): Promise<CategoryDto> {
  return post<CategoryDto>('/api/categories', { name, slug: slug?.trim() || null })
}

/** 更新分类；slug 留空保留原 slug（不会自动改写已有地址） */
export function updateCategory(
  id: string,
  name: string,
  version: number,
  slug?: string,
): Promise<CategoryDto> {
  return put<CategoryDto>(`/api/categories/${id}`, {
    name,
    version,
    slug: slug?.trim() || null,
  })
}

export function deleteCategory(id: string, version: number): Promise<null> {
  return del<null>(`/api/categories/${id}?version=${version}`)
}
