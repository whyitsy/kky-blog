import { test } from 'node:test'
import assert from 'node:assert/strict'
import { visibleAdminItems } from '../src/utils/adminList.ts'

const authors = [
  { id: 'a1', name: 'Alice' },
  { id: 'a2', name: 'Bob' },
  { id: 'a3', name: 'Carol' },
]

test('管理员列表：编辑中的条目从下方列表隐藏，其余顺序不变', () => {
  assert.deepEqual(visibleAdminItems(authors, null).map((a) => a.id), ['a1', 'a2', 'a3'])
  assert.deepEqual(visibleAdminItems(authors, 'a2').map((a) => a.id), ['a1', 'a3'])
  assert.deepEqual(visibleAdminItems(authors, 'missing').map((a) => a.id), ['a1', 'a2', 'a3'])
  assert.notEqual(visibleAdminItems(authors, null), authors, '始终返回新数组，避免调用方修改共享列表')
  assert.equal(authors.length, 3, '不修改原始列表')
})
