import { post } from './http'
import type { SlugBackfillResultDto } from '@/types'

/**
 * 管理端 slug 回填（AdminOnly）：用 DeepSeek 替换仍是 fallback 形态
 * （`post-xxxxxxxxxxxx` 等）的存量文章/分类/标签 slug；人工设置过的不会被改动。
 *
 * 后端默认每类最多处理 50 条（最大 200），可能较慢；
 * 返回里的 `*Remaining` 表示剩余占位条数，非 0 时可再次调用。
 */
export function backfillSlugs(limit?: number): Promise<SlugBackfillResultDto> {
  const path =
    limit && limit > 0
      ? `/api/admin/seo/backfill-slugs?limit=${encodeURIComponent(String(limit))}`
      : '/api/admin/seo/backfill-slugs'
  return post<SlugBackfillResultDto>(path)
}
