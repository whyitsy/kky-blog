import { test } from 'node:test'
import assert from 'node:assert/strict'
import {
  ADMIN_NAV_PREFS_STORAGE_KEY,
  ADMIN_NAV_PREFS_VERSION,
  firstAdminNavPath,
  loadAdminNavPrefs,
  moveAdminNavItem,
  normalizeAdminNavPrefs,
  orderedAdminNavItems,
  parseAdminNavPrefs,
  reorderAdminNav,
  resetAdminNavPrefs,
  saveAdminNavPrefs,
  serializeAdminNavPrefs,
  type AdminNavStorage,
} from '../src/utils/adminNavPreferences.ts'
import { ADMIN_NAV_ITEMS, type AdminNavItem } from '../src/utils/adminNavigation.ts'

const ALL = ADMIN_NAV_ITEMS.map((item) => item.to)

function memoryStorage(initial: Record<string, string> = {}): AdminNavStorage & {
  data: Record<string, string>
} {
  const data: Record<string, string> = { ...initial }
  return {
    data,
    getItem(key) {
      return Object.prototype.hasOwnProperty.call(data, key) ? data[key]! : null
    },
    setItem(key, value) {
      data[key] = value
    },
  }
}

test('无配置时使用默认顺序', () => {
  const prefs = normalizeAdminNavPrefs(null)
  assert.deepEqual(prefs.order, ALL)
  assert.equal(prefs.order.length, ADMIN_NAV_ITEMS.length)
  // 默认顺序与 ADMIN_NAV_ITEMS 保持一致（文章管理→数据看板→分类管理…）
  assert.deepEqual(
    orderedAdminNavItems(prefs).map((item) => item.to),
    ALL,
  )
  assert.deepEqual(
    orderedAdminNavItems(prefs).map((item) => item.label),
    ADMIN_NAV_ITEMS.map((item) => item.label),
  )
})

test('normalize：按 to 去重、剔除未知项，并按默认顺序补齐新项', () => {
  const prefs = normalizeAdminNavPrefs({
    order: ['/admin/tags', '/admin/removed', '/admin/posts', '/admin/tags', 42, null],
    // v1 遗留字段必须被忽略；旧的显示开关已移除，任何页面都不应再被隐藏
    hidden: ['/admin/tags', '/admin/site'],
  })
  assert.deepEqual(prefs.order, [
    '/admin/tags',
    '/admin/posts',
    ...ALL.filter((to) => to !== '/admin/tags' && to !== '/admin/posts'),
  ])
  assert.equal('hidden' in prefs, false)
  // 新项不会因为旧顺序里没有而被丢掉
  assert.equal(new Set(prefs.order).size, ADMIN_NAV_ITEMS.length)
  assert.deepEqual([...prefs.order].sort(), [...ALL].sort())
})

test('normalize：ADMIN_NAV_ITEMS 新增条目时自动补进旧配置', () => {
  const futureItems: AdminNavItem[] = [
    ...ADMIN_NAV_ITEMS,
    { to: '/admin/extra', label: '新功能', icon: '' },
  ]
  const prefs = normalizeAdminNavPrefs({ order: ['/admin/site', '/gone'] }, futureItems)
  assert.equal(prefs.order[0], '/admin/site')
  assert.equal(prefs.order[prefs.order.length - 1], '/admin/extra')
  assert.deepEqual([...prefs.order].sort(), futureItems.map((item) => item.to).sort())
  assert.equal(orderedAdminNavItems(prefs, futureItems).length, futureItems.length)
})

test('normalize：非法结构回退默认，不抛异常', () => {
  for (const raw of [undefined, null, 'oops', 1, true, [], ['/admin/posts'], { order: 'nope' }]) {
    assert.deepEqual(normalizeAdminNavPrefs(raw).order, ALL)
  }
})

test('reorderAdminNav：from 按 before/after 目标落位，且不丢失任何项', () => {
  const base = normalizeAdminNavPrefs(null)

  const movedToFront = reorderAdminNav(base, '/admin/site', '/admin/posts', 'before')
  assert.deepEqual(movedToFront.order, ['/admin/site', ...ALL.filter((to) => to !== '/admin/site')])

  const movedToEnd = reorderAdminNav(base, '/admin/posts', '/admin/site', 'after')
  assert.deepEqual(movedToEnd.order, [...ALL.filter((to) => to !== '/admin/posts' && to !== '/admin/site'), '/admin/site', '/admin/posts'])

  const middle = reorderAdminNav(base, '/admin/analytics', '/admin/site', 'before')
  assert.deepEqual(middle.order, [
    ...ALL.filter((to) => to !== '/admin/analytics' && to !== '/admin/site'),
    '/admin/analytics',
    '/admin/site',
  ])
  assert.equal(middle.order.length, ALL.length)
  assert.deepEqual([...middle.order].sort(), [...ALL].sort())

  // 自身/未知项都是安全 no-op
  assert.deepEqual(reorderAdminNav(base, '/admin/posts', '/admin/posts', 'before'), base)
  assert.deepEqual(reorderAdminNav(base, '/admin/nope', '/admin/posts', 'before'), base)
  assert.deepEqual(reorderAdminNav(base, '/admin/posts', '/admin/nope', 'before'), base)
})

test('连续拖动不丢项（快速操作安全）', () => {
  let prefs = normalizeAdminNavPrefs(null)
  prefs = reorderAdminNav(prefs, '/admin/site', '/admin/posts', 'before')
  prefs = reorderAdminNav(prefs, '/admin/tags', '/admin/security', 'after')
  prefs = reorderAdminNav(prefs, '/admin/security', '/admin/posts', 'before')
  prefs = reorderAdminNav(prefs, '/admin/posts', '/admin/users', 'after')

  assert.equal(prefs.order.length, ALL.length)
  assert.deepEqual([...prefs.order].sort(), [...ALL].sort())
})

test('moveAdminNavItem：上移/下移一步，边界与未知项安全', () => {
  const base = normalizeAdminNavPrefs(null)
  assert.deepEqual(moveAdminNavItem(base, '/admin/posts', -1).order, ALL, '首项上移不变')
  assert.deepEqual(moveAdminNavItem(base, '/admin/site', 1).order, ALL, '末项下移不变')

  const up = moveAdminNavItem(base, '/admin/site', -1)
  assert.deepEqual(up.order, [...ALL.slice(0, -2), '/admin/site', '/admin/security'])

  const down = moveAdminNavItem(base, '/admin/posts', 1)
  assert.deepEqual(down.order, ['/admin/analytics', '/admin/posts', ...ALL.slice(2)])

  assert.deepEqual(moveAdminNavItem(base, '/admin/nope', 1), base)
})

test('resetAdminNavPrefs：恢复默认顺序', () => {
  const moved = reorderAdminNav(normalizeAdminNavPrefs(null), '/admin/site', '/admin/posts', 'before')
  assert.deepEqual(resetAdminNavPrefs(), { order: ALL })
  assert.deepEqual(resetAdminNavPrefs(ADMIN_NAV_ITEMS), normalizeAdminNavPrefs(null))
  assert.notDeepEqual(moved, resetAdminNavPrefs())
})

test('parse/serialize：v2 只含顺序；坏 JSON/未知版本回退默认；v1 旧顺序保留', () => {
  const prefs = reorderAdminNav(normalizeAdminNavPrefs(null), '/admin/site', '/admin/posts', 'before')
  const raw = serializeAdminNavPrefs(prefs)
  const record = JSON.parse(raw)
  assert.equal(record.version, ADMIN_NAV_PREFS_VERSION)
  assert.deepEqual(record.order, prefs.order)
  assert.equal('hidden' in record, false)
  assert.deepEqual(parseAdminNavPrefs(raw), prefs)

  // 非法/损坏的存储内容回退默认
  for (const bad of [null, undefined, '', '{', 'null', '[]', '"x"', '{"version":99,"order":["/admin/site"]}']) {
    assert.deepEqual(parseAdminNavPrefs(bad), { order: ALL })
  }

  // 兼容 v1：保留旧顺序，忽略已废弃的 hidden（升级后不再隐藏任何页面）
  const legacyV1 = parseAdminNavPrefs(
    JSON.stringify({ version: 1, order: ['/admin/site', '/gone'], hidden: ['/admin/tags'] }),
  )
  assert.equal(legacyV1.order[0], '/admin/site')
  assert.equal(legacyV1.order.length, ALL.length)
  assert.equal(legacyV1.order.includes('/admin/tags'), true)

  // 无 version 的早期对象同样只读 order
  const legacyNoVersion = parseAdminNavPrefs(
    JSON.stringify({ order: ['/admin/site'], hidden: ['/admin/site'] }),
  )
  assert.equal(legacyNoVersion.order[0], '/admin/site')
  assert.equal(legacyNoVersion.order.length, ALL.length)

  // 类型非字符串时也要容错
  assert.deepEqual(parseAdminNavPrefs(JSON.stringify({ version: 2, order: 'bad' })), { order: ALL })
})

test('load/save：localStorage 往返、版本化存储键、坏数据与存储异常容错', () => {
  const storage = memoryStorage()
  const prefs = reorderAdminNav(normalizeAdminNavPrefs(null), '/admin/site', '/admin/posts', 'before')

  const saved = saveAdminNavPrefs(storage, prefs)
  assert.deepEqual(saved, prefs)
  assert.ok(storage.data[ADMIN_NAV_PREFS_STORAGE_KEY], '必须写到固定 localStorage 键')
  assert.deepEqual(loadAdminNavPrefs(storage), prefs)
  assert.deepEqual(JSON.parse(storage.data[ADMIN_NAV_PREFS_STORAGE_KEY]!).version, ADMIN_NAV_PREFS_VERSION)

  // 存储里是坏数据时回退默认
  const broken = memoryStorage({ [ADMIN_NAV_PREFS_STORAGE_KEY]: 'not-json' })
  assert.deepEqual(loadAdminNavPrefs(broken), { order: ALL })

  // 旧 v1 存储（带 hidden）：保留顺序、补齐新项、忽略 hidden
  const stale = memoryStorage({
    [ADMIN_NAV_PREFS_STORAGE_KEY]: JSON.stringify({
      version: 1,
      order: ['/admin/site', '/admin/old'],
      hidden: ['/admin/site', '/admin/old'],
    }),
  })
  const loaded = loadAdminNavPrefs(stale)
  assert.equal(loaded.order[0], '/admin/site')
  assert.equal(loaded.order.length, ALL.length)
  assert.equal(loaded.order.includes('/admin/site'), true)

  // 无 storage（SSR/隐私模式）与抛异常的 storage 都不能炸
  assert.deepEqual(loadAdminNavPrefs(null), { order: ALL })
  assert.deepEqual(loadAdminNavPrefs(undefined), { order: ALL })
  const throwingGet: AdminNavStorage = {
    getItem() {
      throw new Error('denied')
    },
    setItem() {
      throw new Error('denied')
    },
  }
  assert.deepEqual(loadAdminNavPrefs(throwingGet), { order: ALL })
  assert.deepEqual(saveAdminNavPrefs(throwingGet, prefs), prefs)

  // 保存时写入规范化后的结果（去重、补新项、剔未知项）
  const dirtyStorage = memoryStorage()
  const normalizedSave = saveAdminNavPrefs(dirtyStorage, {
    order: ['/admin/site', '/admin/site', '/admin/gone'],
  })
  assert.equal(normalizedSave.order.length, ALL.length)
  assert.equal(normalizedSave.order[0], '/admin/site')
})

test('旧存储中的 /admin（旧文章管理路径）迁移为 /admin/posts 并保留位置', () => {
  const prefs = parseAdminNavPrefs(
    JSON.stringify({ version: 2, order: ['/admin/site', '/admin', '/admin/analytics'] }),
  )
  assert.deepEqual(prefs.order.slice(0, 3), ['/admin/site', '/admin/posts', '/admin/analytics'])
})

test('firstAdminNavPath：按当前侧栏顺序返回排行第一的功能页，无存储/坏数据回退文章管理', () => {
  assert.equal(firstAdminNavPath(null), '/admin/posts')
  const storage = memoryStorage({
    [ADMIN_NAV_PREFS_STORAGE_KEY]: JSON.stringify({
      version: 2,
      order: ['/admin/analytics', '/admin/posts'],
    }),
  })
  assert.equal(firstAdminNavPath(storage), '/admin/analytics')
  const broken = memoryStorage({ [ADMIN_NAV_PREFS_STORAGE_KEY]: '{bad' })
  assert.equal(firstAdminNavPath(broken), '/admin/posts')
})
