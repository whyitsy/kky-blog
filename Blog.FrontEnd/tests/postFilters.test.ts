import { test } from 'node:test'
import assert from 'node:assert/strict'
import {
  buildPostListQuery,
  createPostListFilters,
  hasActivePostFilters,
  statusToPublished,
} from '../src/utils/postFilters.ts'

test('空筛选只带分页参数，不发送空字符串维度', () => {
  const filters = createPostListFilters()
  const query = buildPostListQuery(filters, { page: 1, pageSize: 20 })

  assert.deepEqual(query, { page: 1, pageSize: 20 })
  assert.equal('categoryId' in query, false)
  assert.equal('tagId' in query, false)
  assert.equal('collectionId' in query, false)
  assert.equal('authorId' in query, false)
  assert.equal('keyword' in query, false)
  assert.equal('published' in query, false)
  assert.equal(hasActivePostFilters(filters), false)
  // 每次创建都是独立对象：重置表单时不会共享可变引用
  assert.notEqual(createPostListFilters(), createPostListFilters())
})

test('发布状态映射：全部不传 published / 已发布 true / 草稿 false', () => {
  assert.equal(statusToPublished(''), undefined)
  assert.equal(statusToPublished('published'), true)
  assert.equal(statusToPublished('draft'), false)

  const base = createPostListFilters()
  assert.deepEqual(
    buildPostListQuery({ ...base, status: 'published' }, { page: 2, pageSize: 20 }),
    { page: 2, pageSize: 20, published: true },
  )
  assert.deepEqual(
    buildPostListQuery({ ...base, status: 'draft' }, { page: 1, pageSize: 20 }),
    { page: 1, pageSize: 20, published: false },
  )
  assert.deepEqual(
    buildPostListQuery({ ...base, status: '' }, { page: 1, pageSize: 20 }),
    { page: 1, pageSize: 20 },
  )
})

test('关键词与各维度 trim 后传递，空白值省略', () => {
  const filters = {
    ...createPostListFilters(),
    keyword: '  分页 筛选 ',
    status: 'published' as const,
    categoryId: ' cat-1 ',
    tagId: 'tag-1',
    collectionId: 'col-1',
    authorId: 'author-1',
  }
  assert.deepEqual(buildPostListQuery(filters, { page: 3, pageSize: 20 }), {
    page: 3,
    pageSize: 20,
    keyword: '分页 筛选',
    published: true,
    categoryId: 'cat-1',
    tagId: 'tag-1',
    collectionId: 'col-1',
    authorId: 'author-1',
  })
  assert.equal(hasActivePostFilters(filters), true)

  const blank = {
    ...createPostListFilters(),
    keyword: '   ',
    categoryId: '  ',
    tagId: '',
    collectionId: ' ',
    authorId: '',
  }
  assert.deepEqual(buildPostListQuery(blank, { page: 1, pageSize: 20 }), {
    page: 1,
    pageSize: 20,
  })
  assert.equal(hasActivePostFilters(blank), false)
})

test('任一维度非空即视为已筛选', () => {
  for (const key of ['keyword', 'categoryId', 'tagId', 'collectionId', 'authorId'] as const) {
    assert.equal(
      hasActivePostFilters({ ...createPostListFilters(), [key]: 'x' }),
      true,
      `${key} 有值时应视为已筛选`,
    )
  }
  assert.equal(hasActivePostFilters({ ...createPostListFilters(), status: 'published' }), true)
  assert.equal(hasActivePostFilters({ ...createPostListFilters(), status: 'draft' }), true)
})

test('未知发布状态容错：不发送 published，也不视为已筛选', () => {
  const filters = { ...createPostListFilters(), status: 'bogus' as never }
  assert.deepEqual(buildPostListQuery(filters, { page: 1, pageSize: 20 }), {
    page: 1,
    pageSize: 20,
  })
  assert.equal(hasActivePostFilters(filters), false)
})
