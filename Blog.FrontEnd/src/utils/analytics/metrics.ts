/**
 * 停留时长 / 滚动深度计算（纯函数）。
 */

/** 停留时长（毫秒）：扣除暂停/后台时间，负数与异常值归零并取整 */
export function computeDwellMs(startedAt: number, now: number, pausedMs = 0): number {
  if (!Number.isFinite(startedAt) || !Number.isFinite(now)) return 0
  const paused = Number.isFinite(pausedMs) ? Math.max(0, pausedMs) : 0
  const elapsed = now - startedAt - paused
  return elapsed > 0 ? Math.round(elapsed) : 0
}

/** 滚动百分比归一到 0-100 并取整 */
export function clampScrollPercent(value: number): number {
  if (!Number.isFinite(value)) return 0
  return Math.min(100, Math.max(0, Math.round(value)))
}

/**
 * 当前滚动百分比。页面不足一屏（无滚动距离）时返回 0——与文章详情页现有
 * `readProgress` 的约定一致，避免“短页面自动算读完”的口径偏差。
 */
export function computeScrollPercent(
  scrollY: number,
  scrollHeight: number,
  viewportHeight: number,
): number {
  if (!Number.isFinite(scrollY) || !Number.isFinite(scrollHeight) || !Number.isFinite(viewportHeight)) {
    return 0
  }
  const scrollable = scrollHeight - viewportHeight
  if (scrollable <= 0) return 0
  return clampScrollPercent((scrollY / scrollable) * 100)
}
