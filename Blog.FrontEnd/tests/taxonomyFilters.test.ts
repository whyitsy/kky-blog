import { test } from 'node:test'
import assert from 'node:assert/strict'
import {
  filterAndSortTaxonomies,
  type TaxonomyFilterItem,
  type TaxonomyFilterOptions,
} from '../src/utils/taxonomyFilters.ts'

const base: TaxonomyFilterItem[] = [
  { name: 'Vue', slug: 'vue', postCount: 3 },
  { name: '后端', slug: 'backend', postCount: 5 },
  { name: 'Alpha', slug: 'alpha', postCount: 0 },
  { name: '算法', slug: 'algorithm', postCount: 2 },
  { name: 'Empty', slug: 'empty', postCount: 0 },
]

const names = (list: TaxonomyFilterItem[]) => list.map((item) => item.name)

test('默认：不筛选不排序时保持原顺序，且不修改入参', () => {
  const snapshot = names(base)
  const byDefault = filterAndSortTaxonomies(base)
  const explicitDefault = filterAndSortTaxonomies(base, { sort: 'default', count: 'all', query: '' })

  assert.deepEqual(names(byDefault), snapshot)
  assert.deepEqual(names(explicitDefault), snapshot)
  assert.notEqual(byDefault, base, '应返回新数组，便于组件安全使用')
  assert.deepEqual(names(base), snapshot, '入参不能被原地排序/删改')
})

test('搜索：名称或 slug 命中，忽略大小写与首尾空白', () => {
  assert.deepEqual(names(filterAndSortTaxonomies(base, { query: '  vUe  ' })), ['Vue'])
  assert.deepEqual(names(filterAndSortTaxonomies(base, { query: 'BACK' })), ['后端'])
  assert.deepEqual(names(filterAndSortTaxonomies(base, { query: '   ' })), names(base))
  assert.deepEqual(filterAndSortTaxonomies(base, { query: '不存在的词' }), [])
})

test('文章数筛选：有文章 / 暂无文章，缺失与非法计数按 0 处理', () => {
  assert.deepEqual(names(filterAndSortTaxonomies(base, { count: 'withPosts' })), ['Vue', '后端', '算法'])
  assert.deepEqual(names(filterAndSortTaxonomies(base, { count: 'withoutPosts' })), ['Alpha', 'Empty'])
  assert.deepEqual(names(filterAndSortTaxonomies(base, { count: 'all' })), names(base))

  const withMissing: TaxonomyFilterItem[] = [
    { name: '有文章', slug: 'a', postCount: 2 },
    { name: '缺计数', slug: 'b' },
    { name: '空计数', slug: 'c', postCount: null },
    { name: '负计数', slug: 'd', postCount: -1 },
    { name: '小数', slug: 'e', postCount: 0.5 },
  ]
  assert.deepEqual(
    names(filterAndSortTaxonomies(withMissing, { count: 'withoutPosts' })),
    ['缺计数', '空计数', '负计数'],
  )
  assert.deepEqual(
    names(filterAndSortTaxonomies(withMissing, { count: 'withPosts' })),
    ['有文章', '小数'],
  )
})

test('排序：默认 / 文章数降序 / 文章数升序 / 名称 A→Z', () => {
  assert.deepEqual(names(filterAndSortTaxonomies(base, { sort: 'default' })), names(base))
  assert.deepEqual(
    names(filterAndSortTaxonomies(base, { sort: 'postCountDesc' })),
    ['后端', 'Vue', '算法', 'Alpha', 'Empty'],
  )
  assert.deepEqual(
    names(filterAndSortTaxonomies(base, { sort: 'postCountAsc' })),
    ['Alpha', 'Empty', '算法', 'Vue', '后端'],
  )
  // localeCompare('zh-Hans-CN')：中文按拼音（后 hou < 算 suan），英文按字母
  assert.deepEqual(
    names(filterAndSortTaxonomies(base, { sort: 'nameAsc' })),
    ['后端', '算法', 'Alpha', 'Empty', 'Vue'],
  )
})

test('排序稳定性：值相同保持原相对顺序，筛选与排序可组合', () => {
  const tied: TaxonomyFilterItem[] = [
    { name: 'Beta', slug: 'b', postCount: 1 },
    { name: 'Alpha', slug: 'a', postCount: 1 },
    { name: 'Gamma', slug: 'g', postCount: 1 },
    { name: 'Delta', slug: 'd', postCount: 1 },
  ]
  // 文章数全相同：无论升序降序都不能重排
  assert.deepEqual(names(filterAndSortTaxonomies(tied, { sort: 'postCountDesc' })), names(tied))
  assert.deepEqual(names(filterAndSortTaxonomies(tied, { sort: 'postCountAsc' })), names(tied))
  // 名称相同（不同 slug）：保持原顺序，而不是按 slug 或引擎实现随机打乱
  const sameName: TaxonomyFilterItem[] = [
    { name: '同名', slug: 'same-b', postCount: 0 },
    { name: '同名', slug: 'same-a', postCount: 0 },
  ]
  assert.deepEqual(
    filterAndSortTaxonomies(sameName, { sort: 'nameAsc' }).map((item) => item.slug),
    ['same-b', 'same-a'],
  )
  // 搜索 + 文章数降序：'a' 命中 后端(backend)、Alpha、算法(algorithm)
  assert.deepEqual(
    names(filterAndSortTaxonomies(base, { query: 'a', sort: 'postCountDesc' })),
    ['后端', '算法', 'Alpha'],
  )
})

test('容错：缺失字段、未知选项、非数组/空选项都不抛错', () => {
  const messy = [
    { name: null, slug: null, postCount: null },
    { name: '正常', slug: 'ok', postCount: 1 },
    null,
  ] as unknown as TaxonomyFilterItem[]

  // 未知 count/sort 退回默认：不筛文章数、保持原顺序；null 项被跳过
  const tolerated = filterAndSortTaxonomies(messy, {
    query: '   ',
    count: 'bogus',
    sort: 'bogus',
  } as unknown as TaxonomyFilterOptions)
  assert.deepEqual(
    tolerated.map((item) => item?.name ?? null),
    [null, '正常'],
  )

  // 非字符串搜索词视为空 → 全部返回
  assert.deepEqual(
    names(filterAndSortTaxonomies(base, { query: 123 } as unknown as TaxonomyFilterOptions)),
    names(base),
  )
  // 非数组 items → 空数组
  assert.deepEqual(
    filterAndSortTaxonomies(null as unknown as TaxonomyFilterItem[], { query: 'x' }),
    [],
  )
  // 空 options → 默认行为
  assert.deepEqual(
    names(filterAndSortTaxonomies(base, null as unknown as TaxonomyFilterOptions)),
    names(base),
  )
})
