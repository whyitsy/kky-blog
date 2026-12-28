/**
 * 归档懒加载的纯函数（Node 单测直接导入，不依赖 Vue / 路由）。
 */
import type { ArchiveGroupDto } from '@/types'

/** 月份组唯一键：同年同月只保留一个组 */
function groupKey(group: ArchiveGroupDto): string {
  return `${group.year}-${group.month}`
}

/**
 * 合并归档月份组：已有组保持原有顺序，只追加尚未出现过的月份组。
 * 用于「首屏 groups + 后续懒加载页」的追加，避免分页重叠或重复请求造成重复的年份/月份标题。
 * 返回新数组，不修改入参。
 */
export function mergeArchiveGroups(
  existing: readonly ArchiveGroupDto[],
  incoming: readonly ArchiveGroupDto[],
): ArchiveGroupDto[] {
  const seen = new Set(existing.map(groupKey))
  const merged = [...existing]
  for (const group of incoming) {
    const key = groupKey(group)
    if (seen.has(key)) continue
    seen.add(key)
    merged.push(group)
  }
  return merged
}
