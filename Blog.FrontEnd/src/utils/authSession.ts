/**
 * 本地会话时间判断（纯函数）。
 *
 * ⚠️ 必须是普通函数，不要包进 Pinia getter：
 * getter 在 Pinia 里是 computed，只会在响应式 state 变化时重新求值；
 * 而 Date.now() 不是响应式依赖。把到期判断写成 getter 会得到一次缓存后的
 * `false`，之后即使时间过了也仍然返回 `false` —— 表现为「到点后不跳登录页」。
 * store action / 路由守卫 / 定时器每次都应调用本函数重新取当前时间。
 */
export function isSessionExpired(
  expiresAt: string | null | undefined,
  now: number = Date.now(),
): boolean {
  if (!expiresAt) return false
  const timestamp = new Date(expiresAt).getTime()
  // 损坏/非 ISO 的本地时间按已过期处理，避免带着不明状态继续访问后台
  return !Number.isFinite(timestamp) || timestamp <= now
}
