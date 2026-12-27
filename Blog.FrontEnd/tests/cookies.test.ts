import { test } from 'node:test'
import assert from 'node:assert/strict'
import {
  MODE_COOKIE_NAME,
  THEME_COOKIE_NAME,
  UI_COOKIE_MAX_AGE,
  parseCookieHeader,
  pickPreference,
  readCookieFromHeader,
  serializeUiCookie,
} from '../src/utils/cookies.ts'
import { routeDataKey, isLegacyFilterQuery, normalizeKeywordQuery, normalizePageQuery, routeNeedsPageData } from '../src/ssr/routeKeys.ts'
import { serializeBootstrapState } from '../src/ssr/state.ts'
import { isPublicRouteName, PUBLIC_ROUTE_NAMES } from '../src/ssr/types.ts'

test('Cookie 解析：首尾空白、URL 解码、同名取最后一个、忽略非法片段', () => {
  assert.deepEqual(parseCookieHeader('blog-ui-theme=paper; blog-ui-mode=ink'), {
    'blog-ui-theme': 'paper',
    'blog-ui-mode': 'ink',
  })
  assert.deepEqual(parseCookieHeader(' a = hello%20world ; b=1=2; ;=x; c'), {
    a: 'hello world',
    b: '1=2',
  })
  assert.equal(parseCookieHeader('x=1; x=2').x, '2')
  assert.deepEqual(parseCookieHeader(''), {})
  assert.deepEqual(parseCookieHeader(undefined), {})
  assert.equal(readCookieFromHeader('x=y', 'x'), 'y')
  assert.equal(readCookieFromHeader('x=y', 'z'), '')
})

test('主题 Cookie 序列化：第一方可读、SameSite=Lax、HTTPS 才加 Secure', () => {
  const cookie = serializeUiCookie(THEME_COOKIE_NAME, 'paper', false)
  assert.match(cookie, /^blog-ui-theme=paper;/)
  assert.match(cookie, /Path=\//)
  assert.match(cookie, new RegExp(`Max-Age=${UI_COOKIE_MAX_AGE}`))
  assert.match(cookie, /SameSite=Lax/)
  assert.ok(!cookie.includes('HttpOnly'))
  assert.ok(!cookie.includes('Secure'))
  assert.ok(serializeUiCookie(MODE_COOKIE_NAME, 'ink', true).endsWith('; Secure'))
  assert.match(serializeUiCookie('x', 'a b'), /^x=a%20b;/)
})

test('主题偏好优先级：Cookie > localStorage > 构建期默认值，且非法值被忽略', () => {
  const isValidTheme = (id: string) => ['aurora', 'paper'].includes(id)
  assert.equal(pickPreference(['paper', 'aurora', 'aurora'], isValidTheme, 'aurora'), 'paper')
  assert.equal(pickPreference(['evil', 'paper', 'aurora'], isValidTheme, 'aurora'), 'paper')
  // 旧版只有 localStorage（cookie 缺失）时仍能迁移
  assert.equal(pickPreference(['', 'paper', 'aurora'], isValidTheme, 'aurora'), 'paper')
  assert.equal(pickPreference(['', '', 'aurora'], isValidTheme, 'aurora'), 'aurora')
  assert.equal(pickPreference(['evil', ''], isValidTheme, 'aurora'), 'aurora')
  assert.equal(pickPreference([undefined, null, '  '], isValidTheme, 'aurora'), 'aurora')
})

test('路由数据 key：稳定、含 slug 与相关 query，忽略空 query', () => {
  const key = (name: string, params: Record<string, string>, query: Record<string, unknown>) =>
    routeDataKey({ name, params, query } as never)
  assert.equal(key('post-detail', { slug: 'abc' }, {}), 'post-detail|abc|')
  assert.equal(key('post-list', {}, { keyword: 'vue', page: '2' }), 'post-list||keyword=vue&page=2')
  assert.equal(key('post-list', {}, { page: '2', keyword: 'vue' }), 'post-list||keyword=vue&page=2')
  assert.equal(key('post-list', {}, { page: 2 }), 'post-list||page=2')
  assert.equal(key('post-list', {}, { keyword: '' }), 'post-list||')
  assert.equal(key('home', {}, {}), 'home||')
  assert.equal(key('post-detail', { slug: 'a' }, { utm_source: 'x' }), 'post-detail|a|utm_source=x')
  assert.notEqual(key('post-detail', { slug: 'a' }, {}), key('post-detail', { slug: 'b' }, {}))
})

test('旧筛选 query 判定与分页/关键词规范化', () => {
  const route = (query: Record<string, unknown>, name = 'post-list') => ({ name, query }) as never
  assert.equal(isLegacyFilterQuery(route({ categoryId: 'c1' })), true)
  assert.equal(isLegacyFilterQuery(route({ tagId: 't1' })), true)
  assert.equal(isLegacyFilterQuery(route({ collectionId: 'x' })), true)
  assert.equal(isLegacyFilterQuery(route({ authorId: 'x' })), true)
  assert.equal(isLegacyFilterQuery(route({ keyword: 'vue', page: '2' })), false)
  assert.equal(isLegacyFilterQuery(route({ categoryId: '' })), false)
  assert.equal(isLegacyFilterQuery(route({ categoryId: 'c1' }, 'home')), false)
  assert.equal(normalizePageQuery('2'), 2)
  assert.equal(normalizePageQuery('0'), 1)
  assert.equal(normalizePageQuery(['3', '4']), 3)
  assert.equal(normalizePageQuery(undefined), 1)
  assert.equal(normalizeKeywordQuery('  vue  '), 'vue')
  assert.equal(normalizeKeywordQuery(['vue', 'x']), 'vue')
  assert.equal(normalizeKeywordQuery(undefined), '')
})

test('公开路由名与数据需求判定', () => {
  assert.ok(isPublicRouteName('home'))
  assert.ok(isPublicRouteName('not-found'))
  assert.ok(!isPublicRouteName('admin-posts'))
  assert.ok(!isPublicRouteName(null))
  assert.equal(PUBLIC_ROUTE_NAMES.includes('privacy'), true)
  assert.equal(routeNeedsPageData('home'), true)
  assert.equal(routeNeedsPageData('post-detail'), true)
  assert.equal(routeNeedsPageData('privacy'), false)
  assert.equal(routeNeedsPageData('not-found'), false)
  assert.equal(routeNeedsPageData('login'), false)
})

test('首屏状态序列化：转义 < > & 与行分隔符，防止提前闭合脚本', () => {
  const state = {
    site: { config: { siteName: 'a</script><script>alert(1)</script>' }, socialLinks: [], stats: null, loaded: true },
    pageData: { 'x|y|': { status: 'error' as const } },
    runtime: { publicBaseUrl: 'https://www.kkynet.site', visualSeed: 1, nowIso: '2026-12-28T00:00:00.000Z' },
    theme: { themeId: 'aurora', modeId: 'dark' },
  }
  const serialized = serializeBootstrapState(state)
  assert.ok(!serialized.includes('<'))
  assert.ok(!serialized.includes('>'))
  assert.ok(!serialized.includes('&'))
  assert.ok(!serialized.includes('</script'))
  const parsed = JSON.parse(serialized)
  assert.equal(parsed.site.config.siteName, state.site.config.siteName)
  assert.deepEqual(parsed.pageData, state.pageData)
})

test('水合决策：SSR 主题与浏览器解析一致才 hydrate；不一致走客户端渲染（旧 localStorage 迁移）', async () => {
  const { resolveClientHydration } = await import('../src/ssr/hydration.ts')
  const browser = { themeId: 'paper', modeId: 'ink' }
  assert.deepEqual(
    resolveClientHydration({ themeId: 'paper', modeId: 'ink' }, browser),
    { hydrate: true, theme: browser },
  )
  // 旧版 localStorage=paper，但本次 SSR 没有 Cookie 仍按默认 aurora/dark 渲染 → 不 hydrate
  assert.deepEqual(
    resolveClientHydration({ themeId: 'aurora', modeId: 'dark' }, browser),
    { hydrate: false, theme: browser },
  )
  // 主题相同但模式不同也不 hydrate
  assert.deepEqual(
    resolveClientHydration({ themeId: 'paper', modeId: 'dusk' }, browser),
    { hydrate: false, theme: browser },
  )
  // 无 SSR 状态（后台 SPA / vite dev）→ 纯客户端渲染
  assert.deepEqual(resolveClientHydration(undefined, browser), { hydrate: false, theme: browser })
  assert.deepEqual(resolveClientHydration({}, browser), { hydrate: false, theme: browser })
})
