/**
 * 分类 / 标签管理页的客户端筛选与排序纯逻辑。
 *
 * 分类与标签列表接口都返回完整数组（无分页、规模小），因此筛选/排序全部在浏览器内完成；
 * 组件只负责绑定状态与展示，规则集中在这里，便于单测与复用。
 */

/** 文章数筛选：全部 / 有文章（postCount > 0）/ 暂无文章（postCount = 0） */
export type TaxonomyCountFilter = 'all' | 'withPosts' | 'withoutPosts'

/** 排序：默认顺序 / 文章数从多到少 / 从少到多 / 名称 A→Z */
export type TaxonomySort = 'default' | 'postCountDesc' | 'postCountAsc' | 'nameAsc'

/** 只依赖分类/标签共有的字段，CategoryDto / TagDto 都满足 */
export interface TaxonomyFilterItem {
  name: string
  slug?: string | null
  postCount?: number | null
}

export interface TaxonomyFilterOptions {
  /** 名称或 slug 的搜索词（忽略首尾空白与大小写；留空表示不过滤） */
  query?: string
  /** 文章数筛选；缺省/未知值按 all 处理（容错） */
  count?: TaxonomyCountFilter
  /** 排序；缺省/未知值按 default 处理（容错） */
  sort?: TaxonomySort
}

export const TAXONOMY_COUNT_FILTERS: readonly TaxonomyCountFilter[] = [
  'all',
  'withPosts',
  'withoutPosts',
]

export const TAXONOMY_SORTS: readonly TaxonomySort[] = [
  'default',
  'postCountDesc',
  'postCountAsc',
  'nameAsc',
]

/** 缺失 / 非法 / 负数文章数一律按 0 处理，避免 NaN 参与比较导致排序结果不确定 */
function postCountOf(item: TaxonomyFilterItem): number {
  const value = item.postCount
  return typeof value === 'number' && Number.isFinite(value) && value > 0 ? value : 0
}

function textOf(value: unknown): string {
  return typeof value === 'string' ? value : ''
}

/** 名称或 slug 命中搜索词（大小写不敏感；空搜索词视为全部命中） */
function matchesQuery(item: TaxonomyFilterItem, needle: string): boolean {
  if (!needle) return true
  return (
    textOf(item.name).toLowerCase().includes(needle) ||
    textOf(item.slug).toLowerCase().includes(needle)
  )
}

function isKnownCountFilter(value: unknown): value is TaxonomyCountFilter {
  return typeof value === 'string' && (TAXONOMY_COUNT_FILTERS as readonly string[]).includes(value)
}

function isKnownSort(value: unknown): value is TaxonomySort {
  return typeof value === 'string' && (TAXONOMY_SORTS as readonly string[]).includes(value)
}

/**
 * 过滤 + 排序分类/标签，返回新数组（不修改入参）。
 *
 * 规则：
 *   - 搜索：名称或 slug 包含关键字，忽略首尾空白与大小写；空白搜索词 = 不过滤
 *   - 文章数：withPosts → postCount > 0；withoutPosts → postCount = 0
 *     （缺失/非法 postCount 视为 0）
 *   - 排序：default 保持原顺序；postCountDesc / postCountAsc 按文章数；nameAsc 用
 *     localeCompare('zh-Hans-CN')（中文按拼音、英文按字母）
 *   - 稳定排序：值相同（或未知排序）时保持原列表相对顺序（显式携带原下标，
 *     不依赖运行时 sort 的稳定性）
 *   - 容错：未知的 count/sort 退回默认；非字符串 query 当作空；非数组 items 返回空数组
 */
export function filterAndSortTaxonomies<T extends TaxonomyFilterItem>(
  items: readonly T[],
  options: TaxonomyFilterOptions = {},
): T[] {
  const list = Array.isArray(items) ? items : []
  const safeOptions: TaxonomyFilterOptions =
    options && typeof options === 'object' ? options : {}

  const needle = textOf(safeOptions.query).trim().toLowerCase()
  const countFilter: TaxonomyCountFilter = isKnownCountFilter(safeOptions.count)
    ? safeOptions.count
    : 'all'
  const sort: TaxonomySort = isKnownSort(safeOptions.sort) ? safeOptions.sort : 'default'

  // 过滤后保留下标：排序时用它做最终 tie-break，保证稳定性
  const kept: { item: T; index: number }[] = []
  list.forEach((item, index) => {
    if (item === null || item === undefined) return
    if (!matchesQuery(item, needle)) return
    const postCount = postCountOf(item)
    if (countFilter === 'withPosts' && postCount <= 0) return
    if (countFilter === 'withoutPosts' && postCount > 0) return
    kept.push({ item, index })
  })

  if (sort === 'default') return kept.map((entry) => entry.item)

  const compare = (
    a: { item: T; index: number },
    b: { item: T; index: number },
  ): number => {
    let diff = 0
    if (sort === 'postCountDesc') diff = postCountOf(b.item) - postCountOf(a.item)
    else if (sort === 'postCountAsc') diff = postCountOf(a.item) - postCountOf(b.item)
    else if (sort === 'nameAsc') {
      diff = textOf(a.item.name).localeCompare(textOf(b.item.name), 'zh-Hans-CN')
    }
    // 值相同时按原下标，稳定且结果确定
    return diff !== 0 ? diff : a.index - b.index
  }

  return kept.sort(compare).map((entry) => entry.item)
}
