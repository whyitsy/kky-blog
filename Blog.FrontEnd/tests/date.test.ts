import { test } from 'node:test'
import assert from 'node:assert/strict'
import {
  formatSiteDate,
  formatSiteDottedDate,
  formatSiteLongDate,
  formatSiteMonthDay,
  formatSiteWeekday,
  siteDateParts,
  siteWeekOfYear,
  siteWeeksBetween,
  siteYearOf,
} from '../src/utils/date.ts'

test('站点时区（Asia/Shanghai）跨日：UTC 16:30 已是次日', () => {
  const iso = '2026-12-31T16:30:00Z'
  assert.deepEqual(siteDateParts(iso), { year: 2027, month: 1, day: 1, weekday: 5 })
  assert.equal(formatSiteDate(iso), '2027/01/01')
  assert.equal(formatSiteMonthDay(iso), '01-01')
  assert.equal(formatSiteDottedDate(iso), '2027.01.01')
  assert.equal(formatSiteLongDate(iso), '2027 年 1 月 1 日')
  assert.equal(formatSiteWeekday(iso), '星期五')
  assert.equal(siteYearOf(iso), 2027)
})

test('站点时区显示与带时区偏移的 ISO 一致', () => {
  const iso = '2026-12-01T08:00:00+08:00'
  assert.equal(formatSiteDate(iso), '2026/12/01')
  assert.equal(formatSiteMonthDay(iso), '12-01')
  assert.equal(formatSiteWeekday(iso), '星期二')
  assert.equal(iso.length > 0, true)
})

test('非法/空日期安全回退', () => {
  assert.equal(siteDateParts('not-a-date'), null)
  assert.equal(formatSiteDate(null), '')
  assert.equal(formatSiteMonthDay(undefined), '')
  assert.equal(formatSiteDottedDate('bad', '未刊'), '未刊')
  assert.equal(formatSiteLongDate('bad'), '')
  assert.equal(formatSiteWeekday('bad'), '')
  assert.equal(siteYearOf('bad'), null)
  assert.equal(siteWeekOfYear('bad'), 1)
})

test('周数与期号计算在不同运行环境时区下保持一致', () => {
  // 2026-01-01 是周四；2026-01-08 属于第 2 周
  assert.equal(siteWeekOfYear('2026-01-01T12:00:00+08:00'), 1)
  assert.equal(siteWeekOfYear('2026-01-08T12:00:00+08:00'), 2)
  assert.equal(siteWeeksBetween('2024-01-01T00:00:00+08:00', '2024-01-08T00:00:00+08:00'), 2)
  assert.equal(siteWeeksBetween('bad', '2024-01-08T00:00:00+08:00'), null)
})
