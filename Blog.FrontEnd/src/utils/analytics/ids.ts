/**
 * 事件/浏览/搜索关联用的随机 UUID。
 *
 * 优先使用原生 `crypto.randomUUID()`；不可用时退回 `crypto.getRandomValues()`
 * （非安全上下文/旧浏览器）或 Math.random（极端兜底）。不引入第三方依赖。
 * 这些 ID 每次生成、不落盘、不含任何个人身份信息。
 */

const UUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

export function isUuid(value: unknown): value is string {
  return typeof value === 'string' && UUID_PATTERN.test(value)
}

/** 校验通过时返回小写 UUID；非法值返回 undefined（用于清理来自 URL/数据的 id） */
export function normalizeUuid(value: unknown): string | undefined {
  return isUuid(value) ? value.toLowerCase() : undefined
}

/** 把 16 字节随机数格式化为 RFC 4122 v4 UUID（会就地设置版本/变体位） */
export function uuidV4FromBytes(bytes: Uint8Array): string {
  if (bytes.length < 16) throw new Error('生成 UUID 需要至少 16 字节随机数')
  const b = new Uint8Array(16)
  b.set(bytes.subarray(0, 16))
  b[6] = ((b[6] ?? 0) & 0x0f) | 0x40
  b[8] = ((b[8] ?? 0) & 0x3f) | 0x80
  let hex = ''
  for (const byte of b) hex += byte.toString(16).padStart(2, '0')
  return [
    hex.slice(0, 8),
    hex.slice(8, 12),
    hex.slice(12, 16),
    hex.slice(16, 20),
    hex.slice(20, 32),
  ].join('-')
}

export function createUuid(): string {
  const cryptoObj = (globalThis as { crypto?: Crypto }).crypto
  if (cryptoObj && typeof cryptoObj.randomUUID === 'function') {
    return cryptoObj.randomUUID()
  }
  if (cryptoObj && typeof cryptoObj.getRandomValues === 'function') {
    const bytes = new Uint8Array(16)
    cryptoObj.getRandomValues(bytes)
    return uuidV4FromBytes(bytes)
  }
  const bytes = new Uint8Array(16)
  for (let i = 0; i < 16; i++) bytes[i] = Math.floor(Math.random() * 256)
  return uuidV4FromBytes(bytes)
}
