import { test } from 'node:test'
import assert from 'node:assert/strict'
import { mergeArchiveGroups } from '../src/utils/archive.ts'

function group(year: number, month: number, ids: string[]) {
  return {
    year,
    month,
    items: ids.map((id) => ({
      id,
      title: `文章 ${id}`,
      slug: id,
      publishedAt: '2026-12-01T08:00:00+08:00',
    })),
  }
}

test('归档月份组合并：按顺序追加并跳过重复月份组', () => {
  const existing = [group(2026, 12, ['a']), group(2026, 11, ['b'])]
  const incoming = [group(2026, 11, ['b2']), group(2026, 10, ['c']), group(2025, 12, ['d'])]

  const merged = mergeArchiveGroups(existing, incoming)
  assert.deepEqual(
    merged.map((g) => `${g.year}-${g.month}`),
    ['2026-12', '2026-11', '2026-10', '2025-12'],
  )
  // 重复的月份组保留已有内容，不用后来页覆盖
  assert.equal(merged[1]?.items[0]?.id, 'b')
  assert.equal(merged[2]?.items[0]?.id, 'c')
  // 入参不被修改
  assert.equal(existing.length, 2)
  assert.equal(incoming.length, 3)
})

test('归档月份组合并：空输入与跨年顺序保持来源顺序', () => {
  assert.deepEqual(mergeArchiveGroups([], []), [])
  const firstPage = [group(2026, 12, ['a'])]
  const secondPage = [group(2026, 12, ['dup']), group(2025, 12, ['b']), group(2025, 11, ['c'])]
  const merged = mergeArchiveGroups(firstPage, secondPage)
  assert.deepEqual(
    merged.map((g) => `${g.year}-${g.month}`),
    ['2026-12', '2025-12', '2025-11'],
  )
  // 不修改已有数组引用里的元素顺序（返回新数组）
  assert.notEqual(merged, firstPage)
})
