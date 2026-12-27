import { test } from 'node:test'
import assert from 'node:assert/strict'
import { isSessionExpired } from '../src/utils/authSession.ts'

test('本地会话到期判断：空值视为未过期（未登录）', () => {
  assert.equal(isSessionExpired(''), false)
  assert.equal(isSessionExpired(null), false)
  assert.equal(isSessionExpired(undefined), false)
})

test('本地会话到期判断：按时间戳比较，边界时刻算已过期', () => {
  const now = new Date('2026-12-28T01:00:00.000Z').getTime()
  assert.equal(isSessionExpired('2026-12-28T01:00:01.000Z', now), false)
  assert.equal(isSessionExpired('2026-12-28T01:00:00.000Z', now), true)
  assert.equal(isSessionExpired('2026-12-28T00:59:59.000Z', now), true)
})

test('本地会话到期判断：损坏的时间戳按已过期处理', () => {
  assert.equal(isSessionExpired('not-a-date'), true)
})
