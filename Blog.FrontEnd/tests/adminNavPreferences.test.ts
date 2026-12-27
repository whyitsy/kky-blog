import { test } from 'node:test'
import assert from 'node:assert/strict'
import {
  ADMIN_NAV_PREFS_STORAGE_KEY,
  ADMIN_NAV_PREFS_VERSION,
  loadAdminNavPrefs,
  moveAdminNavItem,
  normalizeAdminNavPrefs,
  orderedAdminNavItems,
  parseAdminNavPrefs,
  reorderAdminNav,
  resetAdminNavPrefs,
  saveAdminNavPrefs,
  serializeAdminNavPrefs,
  setHidden,
  visibleAdminNavItems,
  type AdminNavStorage,
} from '../src/utils/adminNavPreferences.ts'
import { ADMIN_NAV_ITEMS, resolveAdminTitle, type AdminNavItem } from '../src/utils/adminNavigation.ts'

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

test('无配置时使用默认顺序且全部显示', () => {
  const prefs = normalizeAdminNavPrefs(null)
  assert.deepEqual(prefs.order, ALL)
  assert.deepEqual(prefs.hidden, [])
  assert.equal(prefs.order.length, ADMIN_NAV_ITEMS.length)
  // 默认顺序与 ADMIN_NAV_ITEMS 保持一致（文章管理→数据看板→分类管理…）
  assert.deepEqual(
    prefs.order.map((to) => orderedAdminNavItems(prefs).find((item) => item.to === to)?.label),
    ADMIN_NAV_ITEMS.map((item) => item.label),
  )
  assert.deepEqual(
    visibleAdminNavItems(prefs).map((item) => item.to),
    ALL,
  )
})

test('normalize：按 to 去重、剔除未知项，并按默认顺序补齐新项', () => {
  const prefs = normalizeAdminNavPrefs({
    order: ['/admin/tags', '/admin/removed', '/admin', '/admin/tags', 42, null],
    hidden: ['/admin/tags', '/admin/removed', '/admin/tags', 7],
  })
  assert.deepEqual(prefs.order, [
    '/admin/tags',
    '/admin',
    ...ALL.filter((to) => to !== '/admin/tags' && to !== '/admin'),
  ])
  assert.deepEqual(prefs.hidden, ['/admin/tags'])
  // 新项不会因为旧顺序里没有而被丢掉
  assert.equal(new Set(prefs.order).size, ADMIN_NAV_ITEMS.length)
  assert.deepEqual([...prefs.order].sort(), [...ALL].sort())
})

test('normalize：ADMIN_NAV_ITEMS 新增条目时自动补进旧配置', () => {
  const futureItems: AdminNavItem[] = [
    ...ADMIN_NAV_ITEMS,
    { to: '/admin/extra', label: '新功能', icon: '' },
  ]
  const prefs = normalizeAdminNavPrefs(
    { order: ['/admin/site', '/gone'], hidden: ['/admin/extra'] },
    futureItems,
  )
  assert.equal(prefs.order[0], '/admin/site')
  assert.equal(prefs.order[prefs.order.length - 1], '/admin/extra')
  assert.deepEqual([...prefs.order].sort(), futureItems.map((item) => item.to).sort())
  assert.deepEqual(prefs.hidden, ['/admin/extra'], '仍存在的新项隐藏状态应保留')
})

test('normalize：非法结构逐字段回退，不抛异常', () => {
  for (const raw of [undefined, null, 'oops', 1, true, [], ['/admin']]) {
    const prefs = normalizeAdminNavPrefs(raw)
    assert.deepEqual(prefs.order, ALL)
    assert.deepEqual(prefs.hidden, [])
  }
  // order 非法回退默认顺序，但合法的 hidden 仍可保留
  const partial = normalizeAdminNavPrefs({ order: 'nope', hidden: ['/admin/site'] })
  assert.deepEqual(partial.order, ALL)
  assert.deepEqual(partial.hidden, ['/admin/site'])
  // hidden 非数组按“全部显示”处理
  const badHidden = normalizeAdminNavPrefs({ order: ['/admin/site'], hidden: { x: 1 } })
  assert.equal(badHidden.order[0], '/admin/site')
  assert.deepEqual(badHidden.hidden, [])
})

test('setHidden：隐藏只影响可见列表，不删除顺序，也不影响标题解析', () => {
  const hidden = setHidden(normalizeAdminNavPrefs(null), '/admin/categories', true)
  assert.deepEqual(hidden.hidden, ['/admin/categories'])
  assert.deepEqual(hidden.order, ALL, '隐藏不改变完整顺序')
  assert.equal(
    visibleAdminNavItems(hidden).some((item) => item.to === '/admin/categories'),
    false,
  )
  assert.equal(orderedAdminNavItems(hidden).length, ADMIN_NAV_ITEMS.length)
  // 高亮/标题始终基于完整 ADMIN_NAV_ITEMS，不因隐藏而丢失
  assert.equal(resolveAdminTitle('/admin/categories'), '分类管理')

  // 幂等 + 重新显示
  const again = setHidden(hidden, '/admin/categories', true)
  assert.deepEqual(again, hidden)
  const shown = setHidden(hidden, '/admin/categories', false)
  assert.deepEqual(shown.hidden, [])
  assert.equal(
    visibleAdminNavItems(shown).some((item) => item.to === '/admin/categories'),
    true,
  )

  // 未知项不进入 hidden，避免脏数据污染
  assert.deepEqual(setHidden(hidden, '/admin/unknown', true), hidden)
})

test('reorderAdminNav：from 按 before/after 目标落位，且不丢失任何项', () => {
  const base = normalizeAdminNavPrefs(null)

  const movedToFront = reorderAdminNav(base, '/admin/site', '/admin', 'before')
  assert.deepEqual(movedToFront.order, ['/admin/site', ...ALL.filter((to) => to !== '/admin/site')])

  const movedToEnd = reorderAdminNav(base, '/admin', '/admin/site', 'after')
  assert.deepEqual(movedToEnd.order, [...ALL.filter((to) => to !== '/admin' && to !== '/admin/site'), '/admin/site', '/admin'])

  const middle = reorderAdminNav(base, '/admin/analytics', '/admin/site', 'before')
  assert.deepEqual(middle.order, [
    ...ALL.filter((to) => to !== '/admin/analytics' && to !== '/admin/site'),
    '/admin/analytics',
    '/admin/site',
  ])
  assert.equal(middle.order.length, ALL.length)
  assert.deepEqual([...middle.order].sort(), [...ALL].sort())

  // 自身/未知项都是安全 no-op
  assert.deepEqual(reorderAdminNav(base, '/admin', '/admin', 'before'), base)
  assert.deepEqual(reorderAdminNav(base, '/admin/nope', '/admin', 'before'), base)
  assert.deepEqual(reorderAdminNav(base, '/admin', '/admin/nope', 'before'), base)
})

test('reorderAdminNav：隐藏项保留，且可跨隐藏项定位', () => {
  const base = setHidden(normalizeAdminNavPrefs(null), '/admin/tags', true)
  const next = reorderAdminNav(base, '/admin/site', '/admin/tags', 'before')
  assert.deepEqual(next.hidden, ['/admin/tags'])
  // 网站配置落在（隐藏的）标签管理之前，其余项顺序不变
  const expectedOrder = ALL.filter((to) => to !== '/admin/site')
  expectedOrder.splice(expectedOrder.indexOf('/admin/tags'), 0, '/admin/site')
  assert.deepEqual(next.order, expectedOrder)
  assert.equal(next.order.length, ALL.length)
  assert.deepEqual([...next.order].sort(), [...ALL].sort())
  // 侧栏可见顺序 = 完整顺序去掉隐藏项
  const visible = visibleAdminNavItems(next).map((item) => item.to)
  assert.deepEqual(visible, expectedOrder.filter((to) => to !== '/admin/tags'))
})

test('连续拖动 + 隐藏交错执行不丢项（并发/快速操作安全）', () => {
  let prefs = normalizeAdminNavPrefs(null)
  prefs = setHidden(prefs, '/admin/analytics', true)
  prefs = reorderAdminNav(prefs, '/admin/site', '/admin', 'before')
  prefs = reorderAdminNav(prefs, '/admin/tags', '/admin/security', 'after')
  prefs = setHidden(prefs, '/admin/collections', true)
  prefs = reorderAdminNav(prefs, '/admin/security', '/admin', 'before')
  prefs = setHidden(prefs, '/admin/analytics', false)
  prefs = reorderAdminNav(prefs, '/admin', '/admin/users', 'after')

  assert.equal(prefs.order.length, ALL.length)
  assert.deepEqual([...prefs.order].sort(), [...ALL].sort())
  assert.deepEqual(prefs.hidden, ['/admin/collections'])
  assert.equal(visibleAdminNavItems(prefs).length, ALL.length - 1)
  assert.equal(prefs.order.includes('/admin/collections'), true)
})

test('moveAdminNavItem：上移/下移一步，边界与未知项安全', () => {
  const base = normalizeAdminNavPrefs(null)
  assert.deepEqual(moveAdminNavItem(base, '/admin', -1).order, ALL, '首项上移不变')
  assert.deepEqual(moveAdminNavItem(base, '/admin/site', 1).order, ALL, '末项下移不变')

  const up = moveAdminNavItem(base, '/admin/site', -1)
  assert.deepEqual(up.order, [...ALL.slice(0, -2), '/admin/site', '/admin/security'])

  const down = moveAdminNavItem(base, '/admin', 1)
  assert.deepEqual(down.order, ['/admin/analytics', '/admin', ...ALL.slice(2)])

  // 隐藏项仍可调整顺序
  const hidden = setHidden(base, '/admin/authors', true)
  const movedHidden = moveAdminNavItem(hidden, '/admin/authors', 1)
  assert.deepEqual(movedHidden.order.slice(3, 5), ['/admin/collections', '/admin/authors'])
  assert.deepEqual(movedHidden.hidden, ['/admin/authors'])

  assert.deepEqual(moveAdminNavItem(base, '/admin/nope', 1), base)
})

test('resetAdminNavPrefs：恢复默认顺序并全部显示', () => {
  let prefs = normalizeAdminNavPrefs(null)
  prefs = setHidden(prefs, '/admin/site', true)
  prefs = reorderAdminNav(prefs, '/admin/site', '/admin', 'before')
  assert.deepEqual(resetAdminNavPrefs(), { order: ALL, hidden: [] })
  assert.deepEqual(resetAdminNavPrefs(ADMIN_NAV_ITEMS), normalizeAdminNavPrefs(null))
})

test('parse/serialize：带版本对象，非法 JSON/版本容错', () => {
  const prefs = reorderAdminNav(setHidden(normalizeAdminNavPrefs(null), '/admin/tags', true), '/admin/site', '/admin', 'before')
  const raw = serializeAdminNavPrefs(prefs)
  const record = JSON.parse(raw)
  assert.equal(record.version, ADMIN_NAV_PREFS_VERSION)
  assert.deepEqual(record.order, prefs.order)
  assert.deepEqual(record.hidden, prefs.hidden)
  assert.deepEqual(parseAdminNavPrefs(raw), prefs)

  // 非法/损坏的存储内容回退默认
  for (const bad of [null, undefined, '', '{', 'null', '[]', '"x"', '{"version":2,"order":["/admin/site"]}']) {
    assert.deepEqual(parseAdminNavPrefs(bad), { order: ALL, hidden: [] })
  }

  // 兼容无 version 的旧对象（按 v1 读取），同时仍然做规范化
  const legacy = parseAdminNavPrefs(JSON.stringify({ order: ['/admin/site', '/gone'], hidden: ['/admin/tags'] }))
  assert.equal(legacy.order[0], '/admin/site')
  assert.equal(legacy.order.length, ALL.length)
  assert.deepEqual(legacy.hidden, ['/admin/tags'])

  // 类型非字符串时也要容错
  assert.deepEqual(parseAdminNavPrefs(JSON.stringify({ version: 1, order: 'bad', hidden: ['/admin/tags'] })), {
    order: ALL,
    hidden: ['/admin/tags'],
  })
})

test('load/save：localStorage 往返、版本化存储键、坏数据与存储异常容错', () => {
  const storage = memoryStorage()
  const prefs = setHidden(normalizeAdminNavPrefs(null), '/admin/site', true)

  const saved = saveAdminNavPrefs(storage, prefs)
  assert.deepEqual(saved, prefs)
  assert.ok(storage.data[ADMIN_NAV_PREFS_STORAGE_KEY], '必须写到固定 localStorage 键')
  assert.deepEqual(loadAdminNavPrefs(storage), prefs)
  assert.deepEqual(JSON.parse(storage.data[ADMIN_NAV_PREFS_STORAGE_KEY]!).version, ADMIN_NAV_PREFS_VERSION)

  // 存储里是坏数据时回退默认
  const broken = memoryStorage({ [ADMIN_NAV_PREFS_STORAGE_KEY]: 'not-json' })
  assert.deepEqual(loadAdminNavPrefs(broken), { order: ALL, hidden: [] })

  // 旧版本/缺少新项的存储：补新项、剔未知项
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
  assert.deepEqual(loaded.hidden, ['/admin/site'])

  // 无 storage（SSR/隐私模式）与抛异常的 storage 都不能炸
  assert.deepEqual(loadAdminNavPrefs(null), { order: ALL, hidden: [] })
  assert.deepEqual(loadAdminNavPrefs(undefined), { order: ALL, hidden: [] })
  const throwingGet: AdminNavStorage = {
    getItem() {
      throw new Error('denied')
    },
    setItem() {
      throw new Error('denied')
    },
  }
  assert.deepEqual(loadAdminNavPrefs(throwingGet), { order: ALL, hidden: [] })
  assert.deepEqual(saveAdminNavPrefs(throwingGet, prefs), prefs)

  // 保存时写入的是规范化后的结果（去重、补新项、剔未知 hidden）
  const dirtyStorage = memoryStorage()
  const normalizedSave = saveAdminNavPrefs(dirtyStorage, {
    order: ['/admin/site', '/admin/site', '/admin/gone'],
    hidden: ['/admin/site', '/admin/gone'],
  })
  assert.equal(normalizedSave.order.length, ALL.length)
  assert.deepEqual(normalizedSave.hidden, ['/admin/site'])
})
