import { test } from 'node:test'
import assert from 'node:assert/strict'
import {
  buildPath,
  categoryPath,
  collectionDetailPath,
  collectionListPath,
  homePagePath,
  isOwnedMediaPath,
  isValidSlug,
  metaDescriptionHint,
  normalizeSlug,
  postListPath,
  postPath,
  seoTitleHint,
  siteDescriptionHint,
  slugInputError,
  tagPath,
  taxonomyPagePath,
} from '../src/utils/seo.ts'

test('slug 规范化：去空白并转小写', () => {
  assert.equal(normalizeSlug('  My-Post  '), 'my-post')
  assert.equal(normalizeSlug(''), '')
})

test('合法 slug：小写字母/数字/单中划线，长度不超过 200', () => {
  for (const slug of ['a', 'hello-world', 'post-2026', 'a-1-b-2']) {
    assert.equal(isValidSlug(slug), true, `应合法：${slug}`)
  }
  // 大写会先规范化再校验（与后端一致）
  assert.equal(isValidSlug('Hello-World'), true)
  assert.equal(isValidSlug('a'.repeat(200)), true)

  for (const slug of [
    '',
    ' ',
    '-leading',
    'trailing-',
    'double--hyphen',
    'has space',
    '中文标题',
    'under_score',
    'a/b',
    'a'.repeat(201),
  ]) {
    assert.equal(isValidSlug(slug), false, `应非法：${slug}`)
  }
})

test('slug 输入提示：留空允许（自动生成/保留原值），非法给出原因', () => {
  assert.equal(slugInputError(''), '')
  assert.equal(slugInputError('   '), '')
  assert.equal(slugInputError('hello-world'), '')
  assert.equal(slugInputError('Hello-World'), '')
  assert.match(slugInputError('bad slug'), /小写字母/)
  assert.match(slugInputError('a'.repeat(201)), /200/)
})

test('规范路径生成：文章/分类/标签', () => {
  assert.equal(postPath('hello-world'), '/post/hello-world')
  assert.equal(categoryPath('backend'), '/categories/backend')
  assert.equal(tagPath('vue'), '/tags/vue')
  assert.equal(tagPath('c sharp'), '/tags/c%20sharp')
})

test('分页路径：第 1 页省略 page，保留搜索 keyword', () => {
  assert.equal(homePagePath(1), '/')
  assert.equal(homePagePath(2), '/?page=2')

  assert.equal(postListPath(), '/posts')
  assert.equal(postListPath({ page: 1 }), '/posts')
  assert.equal(postListPath({ page: 3 }), '/posts?page=3')
  assert.equal(postListPath({ keyword: 'vue' }), '/posts?keyword=vue')
  assert.equal(postListPath({ keyword: 'vue', page: 2 }), '/posts?keyword=vue&page=2')
  assert.equal(postListPath({ keyword: '  ', page: 2 }), '/posts?page=2')

  assert.equal(taxonomyPagePath('/categories/backend', 1), '/categories/backend')
  assert.equal(taxonomyPagePath('/categories/backend', 2), '/categories/backend?page=2')
  assert.equal(taxonomyPagePath('/tags/vue', 2), '/tags/vue?page=2')
})

test('专栏分页路径：第 1 页省略 page，详情路径编码 slug', () => {
  assert.equal(collectionListPath(), '/collections')
  assert.equal(collectionListPath(1), '/collections')
  assert.equal(collectionListPath(2), '/collections?page=2')

  assert.equal(collectionDetailPath('smoke-column'), '/collections/smoke-column')
  assert.equal(collectionDetailPath('smoke-column', 1), '/collections/smoke-column')
  assert.equal(collectionDetailPath('smoke-column', 3), '/collections/smoke-column?page=3')
  assert.equal(collectionDetailPath('c sharp', 2), '/collections/c%20sharp?page=2')
})

test('buildPath 跳过空值并编码 query', () => {
  assert.equal(buildPath('/posts', { keyword: 'hello world', page: undefined }), '/posts?keyword=hello+world')
  assert.equal(buildPath('/posts', {}), '/posts')
  assert.equal(buildPath('/posts', { page: 0 }), '/posts?page=0')
})

test('SEO 标题长度提示：硬上限 200，软建议 60', () => {
  assert.equal(seoTitleHint('').invalid, false)
  assert.match(seoTitleHint('').text, /回退/)

  assert.equal(seoTitleHint('x'.repeat(60)).warning, false)
  assert.equal(seoTitleHint('x'.repeat(61)).warning, true)
  assert.equal(seoTitleHint('x'.repeat(61)).invalid, false)
  assert.equal(seoTitleHint('x'.repeat(200)).invalid, false)
  assert.equal(seoTitleHint('x'.repeat(201)).invalid, true)
  // 前后空白不计入长度
  assert.equal(seoTitleHint(`  ${'x'.repeat(60)}  `).warning, false)
})

test('Meta 描述长度提示：硬上限 300，软建议 80–160', () => {
  assert.equal(metaDescriptionHint('').invalid, false)
  assert.equal(metaDescriptionHint('x'.repeat(80)).warning, false)
  assert.equal(metaDescriptionHint('x'.repeat(160)).warning, false)
  assert.equal(metaDescriptionHint('x'.repeat(79)).warning, true)
  assert.equal(metaDescriptionHint('x'.repeat(79)).invalid, false)
  assert.equal(metaDescriptionHint('x'.repeat(161)).warning, true)
  assert.equal(metaDescriptionHint('x'.repeat(300)).invalid, false)
  assert.equal(metaDescriptionHint('x'.repeat(301)).invalid, true)
})

test('站点描述长度提示：硬上限 300，软建议 80–160', () => {
  assert.equal(siteDescriptionHint('').invalid, false)
  assert.equal(siteDescriptionHint('x'.repeat(80)).warning, false)
  assert.equal(siteDescriptionHint('x'.repeat(161)).warning, true)
  assert.equal(siteDescriptionHint('x'.repeat(300)).invalid, false)
  assert.equal(siteDescriptionHint('x'.repeat(301)).invalid, true)
})

test('站内媒体地址白名单：只接受 /api/files/ 下的受限路径', () => {
  assert.equal(isOwnedMediaPath(''), true)
  assert.equal(isOwnedMediaPath('   '), true)
  assert.equal(isOwnedMediaPath('/api/files/2026/10/a.webp'), true)
  assert.equal(isOwnedMediaPath('/api/files/2026/10/A.PNG'), true)

  for (const bad of [
    'https://evil.com/x.png',
    '//evil.com/x.png',
    'javascript:alert(1)',
    'data:image/png;base64,xx',
    '/api/files/../x.png',
    '/api/files/',
    '/api/files',
    '/api/files/a//b.png',
    '/api/files/a/b/',
    `/api/files/${'a'.repeat(200)}.png`,
    '/api/files/a.png?x=1',
  ]) {
    assert.equal(isOwnedMediaPath(bad), false, `应拒绝：${bad}`)
  }
})
