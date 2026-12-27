import { test } from 'node:test'
import assert from 'node:assert/strict'
import {
  RANGE_PRESETS,
  breakdownLabel,
  deltaDirection,
  detectPreset,
  displayRate,
  errorMessageOf,
  formatCompact,
  formatDateInput,
  formatDateTimeInZone,
  formatDeltaPercent,
  formatDurationMs,
  formatNumber,
  formatPercent,
  maskIp,
  parseDateInput,
  rangeDayCount,
  resolvePresetRange,
  sampleSufficient,
  sourceTypeLabel,
  topNAndOther,
  truncateLabel,
  validateRange,
} from '../src/utils/analyticsFormat.ts'

test('日期范围：预设含今天、默认 30 天、格式固定 yyyy-MM-dd', () => {
  const today = new Date(2026, 11, 28) // 2026-12-28 本地时间
  assert.equal(formatDateInput(today), '2026-12-28')
  assert.deepEqual(resolvePresetRange(30, today), { from: '2026-11-29', to: '2026-12-28' })
  assert.deepEqual(resolvePresetRange(7, today), { from: '2026-12-22', to: '2026-12-28' })
  assert.deepEqual(resolvePresetRange(1, today), { from: '2026-12-28', to: '2026-12-28' })
  assert.equal(RANGE_PRESETS.length, 4)
  assert.deepEqual(
    RANGE_PRESETS.map((p) => p.days),
    [7, 30, 90, 365],
  )
})

test('日期解析与区间校验：非法日期、倒置、超过 365 天都拒绝', () => {
  assert.equal(parseDateInput('2026-02-29'), null, '2026 不是闰年')
  assert.ok(parseDateInput('2024-02-29'))
  assert.equal(parseDateInput('2026/01/01'), null)
  assert.equal(parseDateInput(''), null)

  assert.equal(rangeDayCount('2026-12-01', '2026-12-31'), 31)
  assert.equal(rangeDayCount('bad', '2026-12-31'), null)
  assert.equal(validateRange('2026-12-01', '2026-12-31'), '')
  assert.match(validateRange('2026-12-31', '2026-12-01'), /开始日期不能晚于结束日期/)
  assert.match(validateRange('2025-01-01', '2026-12-31'), /365/)
  assert.match(validateRange('bad', '2026-12-31'), /合法/)
})

test('预设识别：正好匹配预设日期时识别，否则为自定义', () => {
  const today = new Date(2026, 11, 28)
  const r = resolvePresetRange(90, today)
  assert.equal(detectPreset(r.from, r.to, today), '90')
  assert.equal(detectPreset('2026-01-01', '2026-01-31', today), 'custom')
})

test('数字格式：千分位、紧凑单位、空值显示 —', () => {
  assert.equal(formatNumber(1234567), '1,234,567')
  assert.equal(formatNumber(0), '0')
  assert.equal(formatNumber(12.6, 1), '12.6')
  assert.equal(formatNumber(null), '—')
  assert.equal(formatNumber(undefined), '—')
  assert.equal(formatNumber(Number.NaN), '—')

  assert.equal(formatCompact(9999), '9,999')
  assert.equal(formatCompact(12000), '1.2 万')
  assert.equal(formatCompact(100000000), '1 亿')
  assert.equal(formatCompact(123456789), '1.2 亿')
  assert.equal(formatCompact(null), '—')
})

test('百分比与环比：null 不伪装成 0%，上期为 0/缺失显示 —', () => {
  assert.equal(formatPercent(0.1234), '12.3%')
  assert.equal(formatPercent(0), '0.0%')
  assert.equal(formatPercent(null), '—')
  assert.equal(formatPercent(undefined), '—')
  assert.equal(formatPercent(Number.NaN), '—')

  assert.equal(formatDeltaPercent(12.34), '+12.3%')
  assert.equal(formatDeltaPercent(-5), '-5.0%')
  assert.equal(formatDeltaPercent(0), '0.0%')
  assert.equal(formatDeltaPercent(null), '—')

  assert.equal(deltaDirection(1), 'up')
  assert.equal(deltaDirection(-1), 'down')
  assert.equal(deltaDirection(0), 'flat')
  assert.equal(deltaDirection(null), 'none')
})

test('样本阈值：不足 30 时比率不显示（避免小样本百分比误导）', () => {
  assert.equal(sampleSufficient(30), true)
  assert.equal(sampleSufficient(29), false)
  assert.equal(sampleSufficient(null), false)

  assert.equal(displayRate(0.5, 100), '50.0%')
  assert.equal(displayRate(0.5, 29), null)
  assert.equal(displayRate(null, 100), null)
  assert.equal(displayRate(0, 100), '0.0%')
  assert.equal(displayRate(0.5, 30, 10), '50.0%')
})

test('Top N + 其他：只合并剩余项，不丢失计数', () => {
  const items = [
    { name: 'a', value: 10 },
    { name: 'b', value: 8 },
    { name: 'c', value: 5 },
    { name: 'd', value: 2 },
  ]
  assert.deepEqual(topNAndOther(items, 2), [
    { name: 'a', value: 10 },
    { name: 'b', value: 8 },
    { name: '其他', value: 7 },
  ])
  assert.deepEqual(topNAndOther(items, 10), items)
  assert.deepEqual(topNAndOther([], 3), [])
})

test('标签截断与中文映射', () => {
  assert.equal(truncateLabel('short', 10), 'short')
  assert.equal(truncateLabel('1234567890abcdef', 10), '1234567890…')
  assert.equal(sourceTypeLabel('search'), '搜索引擎')
  assert.equal(sourceTypeLabel('direct'), '直接访问')
  assert.equal(sourceTypeLabel('unknown-x'), 'unknown-x')
  assert.equal(sourceTypeLabel(null), '未知')
  assert.equal(breakdownLabel('device', 'mobile'), '移动端')
  assert.equal(breakdownLabel('browser', 'chrome'), 'Chrome')
  assert.equal(breakdownLabel('os', 'macos'), 'macOS')
  assert.equal(breakdownLabel('raw', 'https://example.com'), 'https://example.com')
})

test('时间格式化按站点时区（不按运行环境本地时区）', () => {
  // 2026-12-27T18:30:00Z = Asia/Shanghai 2026-12-28 02:30
  assert.equal(formatDateTimeInZone('2026-12-27T18:30:00Z', 'Asia/Shanghai'), '2026-12-28 02:30')
  assert.equal(formatDateTimeInZone('2026-12-27T18:30:00Z', 'UTC'), '2026-12-27 18:30')
  assert.equal(formatDateTimeInZone(null, 'Asia/Shanghai'), '—')
  assert.equal(formatDateTimeInZone('not-a-date', 'Asia/Shanghai'), '—')
})

test('时长格式化：毫秒/秒/分/小时', () => {
  assert.equal(formatDurationMs(null), '—')
  assert.equal(formatDurationMs(500), '500 ms')
  assert.equal(formatDurationMs(1250), '1.3 秒')
  assert.equal(formatDurationMs(62000), '1 分 2 秒')
  assert.equal(formatDurationMs(120000), '2 分')
  assert.equal(formatDurationMs(3661000), '1 小时 1 分')
})

test('IP 脱敏：IPv4 保留前两段，IPv6 只保留前两段', () => {
  assert.equal(maskIp('203.0.113.42'), '203.0.*.*')
  assert.equal(maskIp('::1'), '****')
  assert.equal(maskIp('2001:db8:85a3::8a2e:370:7334'), '2001:db8:***')
  assert.equal(maskIp(null), '—')
  assert.equal(maskIp('not-an-ip'), '***')
})

test('错误文案兜底：不把异常当空数据', () => {
  assert.equal(errorMessageOf(new Error('服务暂时不可用')), '服务暂时不可用')
  assert.equal(errorMessageOf(new Error('')), '加载失败，请稍后重试')
  assert.equal(errorMessageOf('oops'), '加载失败，请稍后重试')
  assert.equal(errorMessageOf(null, '自定义'), '自定义')
})
