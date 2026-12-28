import { test } from 'node:test'
import assert from 'node:assert/strict'
import {
  detectPrivacySignals,
  hasOptOutCookie,
  isBrowserEnvironment,
  isPrivateAnalyticsPath,
  isTrackingAllowed,
  LOCAL_OPTOUT_KEY,
  readLocalOptOut,
  resolveAnalyticsEnabled,
  writeLocalOptOut,
} from '../src/utils/analytics/privacy.ts'
import type { PrivacySignals, StorageLike } from '../src/utils/analytics/privacy.ts'
import {
  PAGE_VIEW_DEDUPE_MS,
  PAGE_VIEW_HISTORY_KEY,
  readPageViewHistory,
  recordPageView,
  shouldEmitPageView,
  writePageViewHistory,
} from '../src/utils/analytics/dedupe.ts'
import {
  createAnalyticsTracker,
  getAnalyticsPrivacyState,
  installAnalytics,
  trackPageReady,
} from '../src/utils/analytics/index.ts'

function memoryStorage(): StorageLike {
  const data = new Map<string, string>()
  return {
    getItem: (key) => data.get(key) ?? null,
    setItem: (key, value) => {
      data.set(key, value)
    },
    removeItem: (key) => {
      data.delete(key)
    },
  }
}

// ---------------------------------------------------------------- 构建期开关

test('VITE_ANALYTICS_ENABLED 默认仅生产启用，可显式开/关', () => {
  assert.equal(resolveAnalyticsEnabled(undefined, false), false)
  assert.equal(resolveAnalyticsEnabled(undefined, true), true)
  assert.equal(resolveAnalyticsEnabled('', false), false)
  assert.equal(resolveAnalyticsEnabled('', true), true)

  assert.equal(resolveAnalyticsEnabled('true', false), true)
  assert.equal(resolveAnalyticsEnabled('TRUE', false), true)
  assert.equal(resolveAnalyticsEnabled('1', false), true)
  assert.equal(resolveAnalyticsEnabled('on', false), true)

  assert.equal(resolveAnalyticsEnabled('false', true), false)
  assert.equal(resolveAnalyticsEnabled('0', true), false)
  assert.equal(resolveAnalyticsEnabled('off', true), false)

  // 未知值按“仅生产”保守处理，避免本地误开
  assert.equal(resolveAnalyticsEnabled('maybe', false), false)
  assert.equal(resolveAnalyticsEnabled('maybe', true), true)
})

// ---------------------------------------------------------------- 路径/闸门

test('私密路径判断：/admin、/me、/login、/auth 及其子路径', () => {
  for (const path of ['/admin', '/admin/posts', '/admin/x/y', '/me', '/me/posts/new', '/login', '/auth', '/auth/callback']) {
    assert.equal(isPrivateAnalyticsPath(path), true, `应拦截 ${path}`)
  }
  for (const path of ['/', '/privacy', '/posts', '/tags', '/menu', '/author', '/login-help', '/authx']) {
    assert.equal(isPrivateAnalyticsPath(path), false, `不应拦截 ${path}`)
  }
  assert.equal(isPrivateAnalyticsPath('/admin?x=1'), true)
  assert.equal(isPrivateAnalyticsPath(''), false)
})

test('采集闸门：任一停止条件命中即 false', () => {
  const base: PrivacySignals = {
    enabled: true,
    ssr: false,
    dnt: false,
    gpc: false,
    webdriver: false,
    optedOut: false,
    authenticated: false,
    privateRoute: false,
  }
  assert.equal(isTrackingAllowed(base), true)

  const blockers: Array<keyof PrivacySignals> = [
    'enabled',
    'ssr',
    'dnt',
    'gpc',
    'webdriver',
    'optedOut',
    'authenticated',
    'privateRoute',
  ]
  for (const key of blockers) {
    const value = key === 'enabled' ? false : true
    const signals = { ...base, [key]: value }
    assert.equal(isTrackingAllowed(signals), false, `${key} 命中时应停止采集`)
  }
})

test('浏览器隐私信号：DNT=1、GPC、webdriver', () => {
  assert.deepEqual(detectPrivacySignals(null), { dnt: false, gpc: false, webdriver: false })
  assert.deepEqual(detectPrivacySignals({}), { dnt: false, gpc: false, webdriver: false })
  assert.deepEqual(detectPrivacySignals({ doNotTrack: '1' }), { dnt: true, gpc: false, webdriver: false })
  assert.deepEqual(detectPrivacySignals({ doNotTrack: '0' }), { dnt: false, gpc: false, webdriver: false })
  assert.deepEqual(detectPrivacySignals({ doNotTrack: 'yes' }), { dnt: false, gpc: false, webdriver: false })
  assert.deepEqual(detectPrivacySignals({ globalPrivacyControl: true }), {
    dnt: false,
    gpc: true,
    webdriver: false,
  })
  assert.deepEqual(detectPrivacySignals({ webdriver: true }), { dnt: false, gpc: false, webdriver: true })
})

// ---------------------------------------------------------------- 本地退出标记 / Cookie

test('本地退出标记读写，storage 不可用时安全降级', () => {
  const storage = memoryStorage()
  assert.equal(readLocalOptOut(storage), false)

  writeLocalOptOut(true, storage)
  assert.equal(storage.getItem(LOCAL_OPTOUT_KEY), '1')
  assert.equal(readLocalOptOut(storage), true)

  writeLocalOptOut(false, storage)
  assert.equal(storage.getItem(LOCAL_OPTOUT_KEY), null)
  assert.equal(readLocalOptOut(storage), false)

  const broken: StorageLike = {
    getItem() {
      throw new Error('storage disabled')
    },
    setItem() {
      throw new Error('storage disabled')
    },
    removeItem() {
      throw new Error('storage disabled')
    },
  }
  assert.equal(readLocalOptOut(broken), false)
  assert.doesNotThrow(() => writeLocalOptOut(true, broken))
})

test('服务端退出 Cookie 的尽力读取', () => {
  assert.equal(hasOptOutCookie('a=1; blog_optout=1; b=2'), true)
  assert.equal(hasOptOutCookie('blog_optout=true'), true)
  assert.equal(hasOptOutCookie('blog_optout=0'), false)
  assert.equal(hasOptOutCookie('blog_optout=false'), false)
  assert.equal(hasOptOutCookie('blog_optout='), false)
  assert.equal(hasOptOutCookie('blog_optout_x=1'), false)
  assert.equal(hasOptOutCookie(''), false)
  assert.equal(hasOptOutCookie(null), false)
})

// ---------------------------------------------------------------- 30 秒同路径去重

test('page_view 去重：同一路径 30 秒内只记一次，不同路径/超过 30 秒可再记', () => {
  const t0 = 1_000_000
  const windowMs = PAGE_VIEW_DEDUPE_MS
  assert.equal(windowMs, 30_000)
  assert.equal(shouldEmitPageView({}, '/', t0), true)
  assert.equal(shouldEmitPageView({ '/': t0 }, '/', t0 + 1), false)
  assert.equal(shouldEmitPageView({ '/': t0 }, '/', t0 + 29_999), false)
  assert.equal(shouldEmitPageView({ '/': t0 }, '/', t0 + 30_000), true)
  assert.equal(shouldEmitPageView({ '/': t0 }, '/tags', t0 + 1), true)

  const history = recordPageView(recordPageView({}, '/', t0), '/tags', t0 + 5_000)
  assert.deepEqual(history, { '/': t0, '/tags': t0 + 5_000 })

  // 超出窗口的旧条目会在写新记录时清理；同一路径在窗口内保留最近一次
  const pruned = recordPageView({ '/': t0, '/old': t0 - 40_000 }, '/tags', t0 + 30_000)
  assert.deepEqual(pruned, { '/tags': t0 + 30_000 })
})

test('页面浏览历史存取对损坏 JSON/不可用 storage 容错', () => {
  const storage = memoryStorage()
  assert.deepEqual(readPageViewHistory(storage), {})

  const history = recordPageView({}, '/', 100)
  writePageViewHistory(history, storage)
  assert.equal(storage.getItem(PAGE_VIEW_HISTORY_KEY), JSON.stringify({ '/': 100 }))
  assert.deepEqual(readPageViewHistory(storage), { '/': 100 })

  storage.setItem(PAGE_VIEW_HISTORY_KEY, 'not json')
  assert.deepEqual(readPageViewHistory(storage), {})
  storage.setItem(PAGE_VIEW_HISTORY_KEY, '[]')
  assert.deepEqual(readPageViewHistory(storage), {})
  storage.setItem(PAGE_VIEW_HISTORY_KEY, '{"a":"x","b":2}')
  assert.deepEqual(readPageViewHistory(storage), { b: 2 })

  assert.deepEqual(readPageViewHistory(null), {})
  assert.doesNotThrow(() => writePageViewHistory({ '/': 1 }, null))
})

// ---------------------------------------------------------------- SSR 环境安全

test('SSR（Node）环境：导入安全，installAnalytics 不初始化，tracker 不发送', () => {
  assert.equal(isBrowserEnvironment(), false)

  // lifecycle 必须早退，不能读取 window/document 或注册路由钩子
  const tracker = installAnalytics({} as never, { enabled: true, isAuthenticated: () => false })
  assert.equal(tracker, null)

  // 全局包装函数未安装时安全 no-op
  assert.doesNotThrow(() => trackPageReady({ routeName: 'home', targetType: 'home' }))
  assert.equal(getAnalyticsPrivacyState().trackingActive, false)

  const events: unknown[] = []
  const fake = createAnalyticsTracker({
    enabled: true,
    isBrowser: () => false,
    getNavigation: () => ({ path: '/', routeName: 'home' }),
    isAuthenticated: () => false,
    transport: {
      enqueue: (event) => events.push(event),
      flush: async () => {},
      clear: () => {},
      size: () => events.length,
    },
    transportOptions: { fetchImpl: null },
  })
  fake.pageReady({ routeName: 'home', targetType: 'home' })
  fake.trackSearchSubmit({
    searchId: '00000000-0000-4000-8000-000000000001',
    query: 'x',
    resultCount: 0,
    source: 'search-modal',
  })
  assert.equal(events.length, 0)
  assert.equal(fake.getPrivacyState().trackingActive, false)
})
