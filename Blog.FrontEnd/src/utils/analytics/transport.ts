/**
 * 埋点传输层：批量队列、fetch keepalive、失败重试与 sendBeacon 降级。
 *
 * 设计要点：
 *   - 队列阈值 10 条立即发送，否则 5 秒后发送；单批最多 20 条；
 *   - 优先 `fetch(..., { keepalive: true, credentials: 'same-origin' })`；
 *   - 失败最多重试 2 次（指数退避 1s → 2s）；4xx（除 408/429）不重试；
 *   - 重试耗尽后尝试 sendBeacon 兜底一次（同一 eventId 幂等，重复可被后端忽略）；
 *   - 卸载（pagehide）时立即用 keepalive 发送并跳过等待中的退避；
 *   - 退出统计时 `clear()` 清空队列、取消定时器并作废进行中的重试；
 *   - 不弹错、不阻塞页面、不无限重试。
 *
 * 所有依赖（fetch / sendBeacon / 定时器 / sleep）都可注入，方便 node --test 验证；
 * 默认依赖在真正调用时才读取全局对象，模块顶层不访问 window/document。
 */

import type { AnalyticsEvent } from './types.ts'
import { ANALYTICS_COLLECT_ENDPOINT, MAX_ANALYTICS_BATCH_SIZE } from './types.ts'

export const ANALYTICS_FLUSH_THRESHOLD = 10
export const ANALYTICS_FLUSH_INTERVAL_MS = 5000
export const ANALYTICS_MAX_RETRIES = 2
export const ANALYTICS_RETRY_BASE_DELAY_MS = 1000
export const ANALYTICS_MAX_QUEUE_SIZE = 200

export type FetchLike = (
  input: string,
  init?: RequestInit,
) => Promise<Pick<Response, 'ok' | 'status'>>

export type SendBeaconLike = (url: string, data: BodyInit) => boolean

export interface AnalyticsTransportTimers {
  setTimeout: (handler: () => void, delayMs: number) => unknown
  clearTimeout: (handle: unknown) => void
}

export interface AnalyticsTransportOptions {
  endpoint?: string
  /** 采集闸门（enabled / DNT / GPC / 退出 / SSR）；返回 false 时不发送并清空队列 */
  canSend?: () => boolean
  fetchImpl?: FetchLike | null
  sendBeaconImpl?: SendBeaconLike | null
  timers?: Partial<AnalyticsTransportTimers>
  /** 重试等待（默认用 timers.setTimeout）；测试可注入立即 resolve 的函数 */
  sleep?: (delayMs: number) => Promise<void>
  batchSize?: number
  flushThreshold?: number
  flushIntervalMs?: number
  maxRetries?: number
  retryBaseDelayMs?: number
  maxQueueSize?: number
}

export interface AnalyticsTransport {
  enqueue(event: AnalyticsEvent): void
  flush(options?: { unload?: boolean }): Promise<void>
  clear(): void
  size(): number
}

interface AttemptResult {
  ok: boolean
  retryable: boolean
  usedBeacon: boolean
}

const defaultTimers: AnalyticsTransportTimers = {
  setTimeout: (handler, delayMs) => globalThis.setTimeout(handler, delayMs),
  clearTimeout: (handle) => {
    if (handle !== undefined && handle !== null) {
      globalThis.clearTimeout(handle as ReturnType<typeof setTimeout>)
    }
  },
}

function defaultFetch(): FetchLike | null {
  return typeof fetch === 'function' ? (fetch.bind(globalThis) as FetchLike) : null
}

function defaultBeacon(): SendBeaconLike | null {
  if (typeof navigator === 'undefined' || typeof navigator.sendBeacon !== 'function') return null
  return (url, data) => navigator.sendBeacon(url, data)
}

function clampInt(value: number, min: number, max: number): number {
  if (!Number.isFinite(value)) return min
  return Math.min(max, Math.max(min, Math.floor(value)))
}

function isRetryableStatus(status: number): boolean {
  return status === 0 || status === 408 || status === 429 || status >= 500
}

export function createAnalyticsTransport(
  options: AnalyticsTransportOptions = {},
): AnalyticsTransport {
  const endpoint = options.endpoint ?? ANALYTICS_COLLECT_ENDPOINT
  const canSend = options.canSend ?? (() => true)
  const timers: AnalyticsTransportTimers = { ...defaultTimers, ...options.timers }
  const batchSize = clampInt(
    options.batchSize ?? MAX_ANALYTICS_BATCH_SIZE,
    1,
    MAX_ANALYTICS_BATCH_SIZE,
  )
  const flushThreshold = Math.max(1, Math.floor(options.flushThreshold ?? ANALYTICS_FLUSH_THRESHOLD))
  const flushIntervalMs = Math.max(0, options.flushIntervalMs ?? ANALYTICS_FLUSH_INTERVAL_MS)
  const maxRetries = Math.max(0, Math.floor(options.maxRetries ?? ANALYTICS_MAX_RETRIES))
  const retryBaseDelayMs = Math.max(0, options.retryBaseDelayMs ?? ANALYTICS_RETRY_BASE_DELAY_MS)
  const maxQueueSize = Math.max(1, Math.floor(options.maxQueueSize ?? ANALYTICS_MAX_QUEUE_SIZE))

  // fetchImpl/sendBeaconImpl 显式传 null 表示“测试中不可用”；未传时延迟读取全局对象
  const fetchImpl = options.fetchImpl !== undefined ? options.fetchImpl : defaultFetch()
  const beaconImpl = options.sendBeaconImpl !== undefined ? options.sendBeaconImpl : defaultBeacon()
  const sleep =
    options.sleep ??
    ((delayMs: number) =>
      new Promise<void>((resolve) => {
        timers.setTimeout(resolve, delayMs)
      }))

  let queue: AnalyticsEvent[] = []
  let flushTimer: unknown = null
  let currentFlush: Promise<void> | null = null
  /** 每次 clear() 自增；进行中的重试/循环在 epoch 变化后立即停止发送 */
  let epoch = 0

  function clearFlushTimer(): void {
    if (flushTimer !== null) {
      timers.clearTimeout(flushTimer)
      flushTimer = null
    }
  }

  function scheduleFlush(delayMs: number): void {
    if (flushTimer !== null) return
    flushTimer = timers.setTimeout(() => {
      flushTimer = null
      void flush()
    }, delayMs)
  }

  function tryBeacon(events: AnalyticsEvent[]): boolean {
    if (!beaconImpl) return false
    try {
      const payload = JSON.stringify({ events })
      const body: BodyInit =
        typeof Blob !== 'undefined' ? new Blob([payload], { type: 'application/json' }) : payload
      return beaconImpl(endpoint, body) === true
    } catch {
      return false
    }
  }

  async function sendAttempt(events: AnalyticsEvent[]): Promise<AttemptResult> {
    if (!canSend()) return { ok: false, retryable: false, usedBeacon: false }
    if (!fetchImpl) {
      const ok = beaconImpl ? tryBeacon(events) : false
      return { ok, retryable: !ok, usedBeacon: Boolean(beaconImpl) }
    }
    const payload = JSON.stringify({ events })
    try {
      const res = await fetchImpl(endpoint, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: payload,
        keepalive: true,
        credentials: 'same-origin',
      })
      if (res && res.ok) return { ok: true, retryable: false, usedBeacon: false }
      const status = res && typeof res.status === 'number' ? res.status : 0
      return { ok: false, retryable: isRetryableStatus(status), usedBeacon: false }
    } catch {
      return { ok: false, retryable: true, usedBeacon: false }
    }
  }

  async function waitForRetry(delayMs: number, expectedEpoch: number): Promise<boolean> {
    if (delayMs > 0) await sleep(delayMs)
    return expectedEpoch === epoch && canSend()
  }

  async function sendBatchWithRetry(events: AnalyticsEvent[], expectedEpoch: number): Promise<void> {
    let lastAttempt: AttemptResult | null = null
    for (let attempt = 0; attempt <= maxRetries; attempt++) {
      if (expectedEpoch !== epoch || !canSend()) return
      lastAttempt = await sendAttempt(events)
      if (lastAttempt.ok) return
      if (!lastAttempt.retryable) return
      if (attempt < maxRetries) {
        // 等待退避前先检查是否已被退出/闸门关闭，避免无意义的定时器
        if (expectedEpoch !== epoch || !canSend()) return
        const delayMs = retryBaseDelayMs * 2 ** attempt
        const canContinue = await waitForRetry(delayMs, expectedEpoch)
        if (!canContinue) return
      }
    }
    // 重试耗尽：若还没试过 beacon，最后兜底一次（同 eventId 幂等）
    if (
      lastAttempt &&
      lastAttempt.retryable &&
      !lastAttempt.usedBeacon &&
      expectedEpoch === epoch &&
      canSend() &&
      beaconImpl
    ) {
      tryBeacon(events)
    }
  }

  /** 页面卸载时：不等待退避重试，fetch keepalive 失败后直接 beacon 兜底 */
  async function sendUnloadBatch(events: AnalyticsEvent[]): Promise<void> {
    if (!canSend()) return
    if (!fetchImpl) {
      if (beaconImpl) tryBeacon(events)
      return
    }
    const result = await sendAttempt(events)
    if (!result.ok && result.retryable && !result.usedBeacon && beaconImpl) {
      tryBeacon(events)
    }
  }

  async function flushUnload(): Promise<void> {
    clearFlushTimer()
    if (!canSend()) {
      queue = []
      return
    }
    const pending = queue.splice(0)
    if (pending.length === 0) return
    const batches: AnalyticsEvent[][] = []
    for (let i = 0; i < pending.length; i += batchSize) {
      batches.push(pending.slice(i, i + batchSize))
    }
    await Promise.all(batches.map((batch) => sendUnloadBatch(batch)))
  }

  async function runFlush(runEpoch: number): Promise<void> {
    try {
      while (queue.length > 0 && runEpoch === epoch) {
        if (!canSend()) {
          queue = []
          break
        }
        const batch = queue.splice(0, batchSize)
        await sendBatchWithRetry(batch, runEpoch)
      }
    } finally {
      if (runEpoch === epoch) {
        if (!canSend()) {
          queue = []
          clearFlushTimer()
        } else if (queue.length > 0) {
          scheduleFlush(queue.length >= flushThreshold ? 0 : flushIntervalMs)
        }
      } else if (queue.length > 0 && canSend()) {
        scheduleFlush(flushIntervalMs)
      }
    }
  }

  function flush(options: { unload?: boolean } = {}): Promise<void> {
    if (options.unload) return flushUnload()
    if (currentFlush) return currentFlush
    clearFlushTimer()
    if (!canSend()) {
      queue = []
      return Promise.resolve()
    }
    if (queue.length === 0) return Promise.resolve()
    const runEpoch = epoch
    const task = runFlush(runEpoch)
    currentFlush = task
    const clearCurrent = () => {
      if (currentFlush === task) currentFlush = null
      // 极端时序：runFlush 已收尾的同一微任务里有新事件入队且没抢到 flush，
      // 这里补一次调度，避免事件滞留到下次页面交互。
      if (queue.length > 0 && canSend() && !currentFlush) {
        if (queue.length >= flushThreshold) void flush()
        else scheduleFlush(flushIntervalMs)
      }
    }
    task.then(clearCurrent, clearCurrent)
    return task
  }

  function enqueue(event: AnalyticsEvent): void {
    if (!canSend()) return
    queue.push(event)
    if (queue.length > maxQueueSize) {
      queue.splice(0, queue.length - maxQueueSize)
    }
    if (queue.length >= flushThreshold) {
      void flush()
    } else {
      scheduleFlush(flushIntervalMs)
    }
  }

  function clear(): void {
    epoch++
    queue = []
    clearFlushTimer()
    currentFlush = null
  }

  return {
    enqueue,
    flush,
    clear,
    size: () => queue.length,
  }
}
