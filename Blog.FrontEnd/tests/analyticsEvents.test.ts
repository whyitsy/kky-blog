import { test } from 'node:test'
import assert from 'node:assert/strict'
import { createEventFactory } from '../src/utils/analytics/events.ts'
import { createUuid, isUuid, normalizeUuid, uuidV4FromBytes } from '../src/utils/analytics/ids.ts'
import { clampScrollPercent, computeDwellMs, computeScrollPercent } from '../src/utils/analytics/metrics.ts'
import {
  extractOutboundHost,
  isExternalReferrer,
  normalizePosition,
  normalizeResultCount,
  parseUtm,
  resolveExternalReferrer,
  sanitizeHost,
  sanitizePath,
  sanitizeReferrerUrl,
  sanitizeSearchQuery,
  sanitizeText,
  sanitizeUtm,
  truncateCodePoints,
} from '../src/utils/analytics/sanitize.ts'
import type { UtmParams } from '../src/utils/analytics/types.ts'

// ---------------------------------------------------------------- 测试工具

function uuid(n: number): string {
  return `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`
}

function makeFactory() {
  let id = 0
  return createEventFactory({
    now: () => Date.UTC(2026, 11, 27, 12, 0, 0),
    newId: () => uuid(++id),
  })
}

// ---------------------------------------------------------------- UUID

test('createUuid：生成合法且不重复的 v4 UUID', () => {
  const ids = Array.from({ length: 50 }, () => createUuid())
  for (const id of ids) {
    assert.match(id, /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/)
    assert.equal(isUuid(id), true)
  }
  assert.equal(new Set(ids).size, ids.length)
})

test('UUID 校验/归一化与字节格式化', () => {
  assert.equal(isUuid('00000000-0000-4000-8000-000000000001'), true)
  assert.equal(isUuid('not-a-uuid'), false)
  assert.equal(isUuid(null), false)
  assert.equal(isUuid(123), false)

  assert.equal(
    normalizeUuid('00000000-0000-4000-8000-00000000000A'),
    '00000000-0000-4000-8000-00000000000a',
  )
  assert.equal(normalizeUuid('bad'), undefined)

  // 全 0 字节也会被设置成版本 4 / variant 10xx
  assert.equal(uuidV4FromBytes(new Uint8Array(16)), '00000000-0000-4000-8000-000000000000')
  const bytes = new Uint8Array(16)
  bytes.fill(0xab)
  assert.match(uuidV4FromBytes(bytes), /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[ab][0-9a-f]{3}-[0-9a-f]{12}$/)
})

// ---------------------------------------------------------------- 清洗

test('搜索词：去首尾空白、过滤控制字符、按码点截断到 100', () => {
  assert.equal(sanitizeSearchQuery('  vue\nrouter  '), 'vue router')
  assert.equal(sanitizeSearchQuery('a\u0000b\u007f c'), 'a b c')
  assert.equal(Array.from(sanitizeSearchQuery('a'.repeat(150))).length, 100)
  assert.equal(Array.from(sanitizeSearchQuery('😀'.repeat(150))).length, 100)
  assert.equal(sanitizeSearchQuery(undefined), '')
})

test('路径：去 query/hash、去 .. 与多余斜杠、以 / 开头、最长 500', () => {
  assert.equal(sanitizePath('/post/hello?utm_source=x#top'), '/post/hello')
  assert.equal(sanitizePath('/posts//a/../b/'), '/posts/a/b')
  assert.equal(sanitizePath(''), '/')
  assert.equal(sanitizePath('posts/a'), '/posts/a')
  assert.equal(sanitizePath('/' + 'a'.repeat(600)).length, 500)
  assert.equal(sanitizePath('/a\u0000b'), '/ab')
})

test('通用文本/域名清洗', () => {
  assert.equal(sanitizeText('  hello  ', 3), 'hel')
  assert.equal(truncateCodePoints('😀😀', 1), '😀')
  assert.equal(sanitizeHost(' Example.COM. '), 'example.com')
})

test('UTM：只取 utm_* 五个字段，截断 100，空值不发送', () => {
  assert.deepEqual(
    parseUtm(
      '?utm_source=News&utm_medium=email&utm_campaign=launch&utm_term=foo&utm_content=bar&x=1',
    ),
    { source: 'News', medium: 'email', campaign: 'launch', term: 'foo', content: 'bar' },
  )
  assert.equal(parseUtm('?x=1'), undefined)
  assert.equal(parseUtm(''), undefined)
  assert.equal(parseUtm(undefined), undefined)

  const long = parseUtm('?utm_source=' + 'a'.repeat(150) + '&utm_medium=%20%20')
  assert.equal(long?.source?.length, 100)
  assert.equal(long?.medium, undefined)

  assert.equal(parseUtm('?utm_source=%20%20'), undefined)
  assert.equal(sanitizeUtm(null), undefined)
  assert.deepEqual(sanitizeUtm({ source: '  ', medium: 'email' } as UtmParams), { medium: 'email' })
})

test('referrer：去掉 query/fragment/userinfo，仅外站才保留', () => {
  assert.equal(
    sanitizeReferrerUrl('https://user:pass@www.google.com/search?q=secret#frag'),
    'https://www.google.com/search',
  )
  assert.equal(sanitizeReferrerUrl('https://example.com'), 'https://example.com/')
  assert.equal(sanitizeReferrerUrl('javascript:alert(1)'), undefined)
  assert.equal(sanitizeReferrerUrl('not a url'), undefined)

  assert.equal(
    isExternalReferrer('https://www.google.com/search?q=secret', 'https://www.kkynet.site/post/x'),
    true,
  )
  assert.equal(
    isExternalReferrer('https://www.kkynet.site/post/1?x=1', 'https://www.kkynet.site/post/2'),
    false,
  )
  assert.equal(isExternalReferrer('', 'https://www.kkynet.site/'), false)
  assert.equal(resolveExternalReferrer('https://www.kkynet.site/post/1', 'https://www.kkynet.site/'), undefined)
  assert.equal(
    resolveExternalReferrer('https://www.google.com/search?q=secret', 'https://www.kkynet.site/'),
    'https://www.google.com/search',
  )
})

test('外链：只取不同 hostname 的 http(s) 域名，忽略站内/mailto/tel/锚点', () => {
  assert.equal(extractOutboundHost('https://example.com/a?b=1', 'https://www.kkynet.site/'), 'example.com')
  assert.equal(extractOutboundHost('//example.com/x', 'https://www.kkynet.site/'), 'example.com')
  assert.equal(extractOutboundHost('https://EXAMPLE.com:8443/x', 'https://www.kkynet.site/'), 'example.com')
  assert.equal(extractOutboundHost('https://www.kkynet.site/about', 'https://www.kkynet.site/'), undefined)
  assert.equal(extractOutboundHost('mailto:a@b.com', 'https://www.kkynet.site/'), undefined)
  assert.equal(extractOutboundHost('tel:123', 'https://www.kkynet.site/'), undefined)
  assert.equal(extractOutboundHost('javascript:void(0)', 'https://www.kkynet.site/'), undefined)
  assert.equal(extractOutboundHost('#top', 'https://www.kkynet.site/'), undefined)
  assert.equal(extractOutboundHost('/post/1', 'https://www.kkynet.site/'), undefined)
})

test('位次/结果数/滚动/停留计算', () => {
  assert.equal(normalizePosition('2.9'), 2)
  assert.equal(normalizePosition(0), undefined)
  assert.equal(normalizePosition(NaN), undefined)
  assert.equal(normalizeResultCount('5'), 5)
  assert.equal(normalizeResultCount(-1), 0)

  assert.equal(computeDwellMs(1000, 5000), 4000)
  assert.equal(computeDwellMs(1000, 5000, 1500), 2500)
  assert.equal(computeDwellMs(5000, 1000), 0)
  assert.equal(computeDwellMs(NaN, 1000), 0)

  assert.equal(clampScrollPercent(150), 100)
  assert.equal(clampScrollPercent(-2), 0)
  assert.equal(clampScrollPercent(NaN), 0)
  assert.equal(computeScrollPercent(0, 1000, 500), 0)
  assert.equal(computeScrollPercent(250, 1000, 500), 50)
  assert.equal(computeScrollPercent(500, 1000, 500), 100)
  assert.equal(computeScrollPercent(999, 1000, 500), 100)
  // 不足一屏没有滚动距离
  assert.equal(computeScrollPercent(100, 400, 500), 0)
})

// ---------------------------------------------------------------- 事件构建

test('page_view：公共字段/首屏来源/UTM 清洗，且不含任何服务端字段', () => {
  const factory = makeFactory()
  const viewId = uuid(100)
  const postId = uuid(101)
  const searchId = uuid(102)
  const event = factory.pageView({
    viewId,
    routeName: 'post-detail',
    targetType: 'post',
    targetId: postId.toUpperCase(),
    targetSlug: 'hello-world',
    path: '/post/hello-world?utm_source=x#top',
    searchId,
    referrer: 'https://www.google.com/search?q=secret#frag',
    utm: { source: 'News', medium: 'email', campaign: '', term: '  ', content: 'c'.repeat(120) },
  })

  assert.equal(event.eventType, 'page_view')
  assert.equal(event.eventId, uuid(1))
  assert.equal(event.clientAt, '2026-12-27T12:00:00.000Z')
  assert.equal(event.routeName, 'post-detail')
  assert.equal(event.targetType, 'post')
  assert.equal(event.targetId, postId)
  assert.equal(event.targetSlug, 'hello-world')
  assert.equal(event.path, '/post/hello-world')
  assert.equal(event.viewId, viewId)
  assert.equal(event.searchId, searchId)
  assert.equal(event.referrer, 'https://www.google.com/search')
  assert.deepEqual(event.utm, { source: 'News', medium: 'email', content: 'c'.repeat(100) })

  // 前端不得伪造/携带服务端字段
  for (const key of [
    'occurredAt',
    'visitorId',
    'ipAddress',
    'isBot',
    'sourceType',
    'sourceDetail',
    'deviceType',
    'browser',
    'os',
    'country',
    'region',
    'city',
    'userId',
  ]) {
    assert.equal(key in event, false, `不应包含服务端字段 ${key}`)
  }
})

test('page_view：未知可选字段省略；事件工厂只负责脱敏（站内/外站由 tracker 判断）', () => {
  const factory = makeFactory()
  const viewId = uuid(200)
  const minimal = factory.pageView({ viewId, routeName: 'home', targetType: 'home', path: '/' })
  assert.equal('targetId' in minimal, false)
  assert.equal('targetSlug' in minimal, false)
  assert.equal('searchId' in minimal, false)
  assert.equal('referrer' in minimal, false)
  assert.equal('utm' in minimal, false)

  const badTarget = factory.pageView({
    viewId,
    routeName: 'post-list',
    targetType: 'tag',
    targetId: 'not-a-uuid',
    path: '/posts',
  })
  assert.equal('targetId' in badTarget, false)

  const sameSiteRef = factory.pageView({
    viewId,
    routeName: 'home',
    targetType: 'home',
    path: '/',
    referrer: 'https://www.kkynet.site/other',
  })
  // 事件工厂只负责脱敏；站内/外站判断在 tracker（首屏归因）里完成
  assert.equal(sameSiteRef.referrer, 'https://www.kkynet.site/other')
})

test('page_leave：停留取整、滚动钳制 0-100、不带来源字段', () => {
  const factory = makeFactory()
  const viewId = uuid(300)
  const postId = uuid(301)
  const event = factory.pageLeave({
    viewId,
    routeName: 'post-detail',
    targetType: 'post',
    targetId: postId,
    path: '/post/hello',
    dwellMs: 1234.6,
    maxScrollPercent: 140,
    reason: 'route',
  })
  assert.equal(event.eventType, 'page_leave')
  assert.equal(event.viewId, viewId)
  assert.equal(event.dwellMs, 1235)
  assert.equal(event.maxScrollPercent, 100)
  assert.equal(event.reason, 'route')
  assert.equal('referrer' in event, false)
  assert.equal('utm' in event, false)
})

test('search_submit / search_result_click：同一 searchId 关联、query 截断与位置取整', () => {
  const factory = makeFactory()
  const searchId = uuid(400)
  const postId = uuid(401)
  const viewId = uuid(402)

  const submit = factory.searchSubmit({
    searchId,
    query: '  vue\nrouter  ',
    resultCount: 3.8,
    source: 'url-query',
    routeName: 'post-list',
    targetType: 'search',
    targetId: null,
    path: '/posts?keyword=vue',
    viewId,
  })
  assert.equal(submit.eventType, 'search_submit')
  assert.equal(submit.searchId, searchId)
  assert.equal(submit.query, 'vue router')
  assert.equal(submit.resultCount, 3)
  assert.equal(submit.source, 'url-query')
  assert.equal(submit.path, '/posts')
  assert.equal(submit.viewId, viewId)
  assert.equal('targetId' in submit, false)

  const click = factory.searchResultClick({
    searchId,
    postId,
    position: 2.9,
    query: 'vue router',
    resultCount: 3,
    routeName: 'post-list',
    targetType: 'post',
    path: '/posts?keyword=vue',
    viewId,
  })
  assert.equal(click.eventType, 'search_result_click')
  assert.equal(click.searchId, submit.searchId)
  assert.equal(click.postId, postId)
  assert.equal(click.targetId, postId)
  assert.equal(click.position, 2)
  assert.equal(click.query, 'vue router')
  assert.equal(click.resultCount, 3)
  assert.equal(click.path, '/posts')
})

test('post_click / outbound_click 字段', () => {
  const factory = makeFactory()
  const postId = uuid(500)
  const viewId = uuid(501)

  const postClick = factory.postClick({
    postId,
    from: 'home',
    position: null,
    routeName: 'home',
    targetType: 'post',
    targetSlug: 'hello',
    path: '/',
    viewId,
  })
  assert.equal(postClick.eventType, 'post_click')
  assert.equal(postClick.postId, postId)
  assert.equal(postClick.targetId, postId)
  assert.equal(postClick.from, 'home')
  assert.equal(postClick.targetSlug, 'hello')
  assert.equal('position' in postClick, false)

  const withPosition = factory.postClick({
    postId,
    from: 'archive',
    position: 7,
    routeName: 'archive',
    targetType: 'post',
    path: '/archive',
  })
  assert.equal(withPosition.position, 7)

  const outbound = factory.outboundClick({
    targetHost: 'Example.COM.',
    fromPath: '/post/hello?x=1#top',
    routeName: 'post-detail',
    targetType: 'other',
    path: '/post/hello?x=1',
    viewId,
  })
  assert.equal(outbound.eventType, 'outbound_click')
  assert.equal(outbound.targetHost, 'example.com')
  assert.equal(outbound.fromPath, '/post/hello')
  assert.equal(outbound.path, '/post/hello')
  assert.equal(outbound.viewId, viewId)
})
