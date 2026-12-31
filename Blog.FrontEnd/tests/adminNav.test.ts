import { test } from 'node:test'
import assert from 'node:assert/strict'
import {
  ADMIN_NAV_ITEMS,
  isAdminNavActive,
  resolveAdminTitle,
  resolveCurrentAdminNav,
} from '../src/utils/adminNavigation.ts'

test('后台导航：数据看板放在文章管理之后，文章管理使用独立路径 /admin/posts', () => {
  assert.equal(ADMIN_NAV_ITEMS[0].to, '/admin/posts')
  assert.equal(ADMIN_NAV_ITEMS[0].label, '文章管理')
  const analytics = ADMIN_NAV_ITEMS.find((item) => item.to === '/admin/analytics')
  assert.ok(analytics, '必须存在数据看板导航项')
  assert.equal(analytics!.label, '数据看板')
  assert.equal(analytics!.prefix, true, '/admin/analytics/* 子路由需要前缀匹配高亮')
  assert.equal(ADMIN_NAV_ITEMS.indexOf(analytics!), 1, '数据看板建议放在文章管理之后')

  // 文章管理迁移到 /admin/posts；/admin 本身是入口路由，由守卫按侧栏顺序跳转
  assert.equal(resolveCurrentAdminNav('/admin/posts')?.label, '文章管理')
  assert.equal(resolveCurrentAdminNav('/admin/posts/new')?.label, '文章管理')
  assert.equal(resolveCurrentAdminNav('/admin'), null)
  assert.equal(resolveAdminTitle('/admin'), '管理后台')
})

test('最长匹配：/admin/analytics 的子路由高亮数据看板，不会被文章管理抢占', () => {
  for (const path of [
    '/admin/analytics',
    '/admin/analytics/overview',
    '/admin/analytics/content',
    '/admin/analytics/traffic',
    '/admin/analytics/audience',
    '/admin/analytics/search',
    '/admin/analytics/seo',
    '/admin/analytics/ops',
  ]) {
    assert.equal(resolveCurrentAdminNav(path)?.to, '/admin/analytics', `${path} 应高亮数据看板`)
    assert.equal(resolveAdminTitle(path), '数据看板', `${path} 标题应为数据看板`)
  }
})

test('其他后台页面高亮与标题不受影响', () => {
  assert.equal(resolveCurrentAdminNav('/admin/categories')?.label, '分类管理')
  assert.equal(resolveCurrentAdminNav('/admin/site')?.label, '网站配置')
  assert.equal(resolveCurrentAdminNav('/admin/security')?.label, '账号安全')
  assert.equal(resolveAdminTitle('/admin/profile'), '管理后台', '未命中的 /admin 子路径没有导航项')
  assert.equal(resolveAdminTitle('/me'), '管理后台')
})

test('前缀匹配不会误伤相似前缀（/admin/analytics-x 不属于数据看板）', () => {
  const analytics = ADMIN_NAV_ITEMS.find((item) => item.to === '/admin/analytics')!
  // /admin/analytics 本身与 /admin/analytics/* 命中；/admin/analyticsx 不应命中
  assert.equal(isAdminNavActive(analytics, '/admin/analytics'), true)
  assert.equal(isAdminNavActive(analytics, '/admin/analytics/content'), true)
  assert.equal(isAdminNavActive(analytics, '/admin/analytics-x'), false)
  assert.equal(resolveCurrentAdminNav('/admin/analytics-x'), null)
})
