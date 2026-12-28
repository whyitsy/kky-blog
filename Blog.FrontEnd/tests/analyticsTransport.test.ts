import { test } from 'node:test'
import assert from 'node:assert/strict'
import { createAnalyticsTransport } from '../src/utils/analytics/transport.ts'
import type {
  AnalyticsTransportTimers,
  FetchLike,
  SendBeaconLike,
} from '../src/utils/analytics/transport.ts'
import type { AnalyticsEvent } from '../src/utils/analytics/types.ts'

function uuid(n: number): string {
  return `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`
}

function event(n: number): AnalyticsEvent {
  return {
    eventId: uuid(n),
    eventType: 'page_view',
    clientAt: '2026-12-27T12:00:00.000Z',
    viewId: uuid(10_000 + n),
    routeName: 'home',
    targetType: 'home',
    path: '/',
  }
}

interface FetchCall {
  url: string
  init?: RequestInit
}

function createFetch(
  handler: (url: string, init: RequestInit | undefined, index: number) => Promise<{ ok: boolean; status: number }> | { ok: boolean; status: number },
): { calls: FetchCall[]; fetchImpl: FetchLike } {
  const calls: FetchCall[] = []
  const fetchImpl: FetchLike = async (url, init) => {
    const index = calls.length
    calls.push({ url, init })
    return handler(url, init, index)
  }
  return { calls, fetchImpl }
}

interface ManualTimers {
  timers: AnalyticsTransportTimers
  scheduled: Array<{ handle: number; delay: number }>
  pendingCount: () => number
  runNext: () => boolean
}

function createManualTimers(): ManualTimers {
  let next = 1
  const pending = new Map<number, { fn: () => void; delay: number }>()
  const scheduled: Array<{ handle: number; delay: number }> = []
  return {
    scheduled,
    timers: {
      setTimeout: (fn, delay) => {
        const handle = next++
        pending.set(handle, { fn, delay })
        scheduled.push({ handle, delay })
        return handle
      },
      clearTimeout: (handle) => {
        pending.delete(handle as number)
      },
    },
    pendingCount: () => pending.size,
    runNext: () => {
      const first = pending.entries().next()
      if (first.done) return false
      const [handle, item] = first.value
      pending.delete(handle)
      item.fn()
      return true
    },
  }
}

function bodyEvents(call: FetchCall): unknown[] {
  const body = JSON.parse(String(call.init?.body)) as { events: unknown[] }
  return body.events
}

// ---------------------------------------------------------------- 批量发送

test('队列：达到阈值立即发送；同源、JSON、keepalive 选项正确', async () => {
  const manual = createManualTimers()
  const { calls, fetchImpl } = createFetch(async () => ({ ok: true, status: 200 }))
  const transport = createAnalyticsTransport({
    fetchImpl,
    timers: manual.timers,
    sleep: async () => {},
    flushThreshold: 10,
    flushIntervalMs: 5000,
  })

  for (let i = 1; i <= 9; i++) transport.enqueue(event(i))
  assert.equal(calls.length, 0)
  assert.equal(transport.size(), 9)
  assert.equal(manual.scheduled.length, 1)
  assert.equal(manual.scheduled[0]!.delay, 5000)

  transport.enqueue(event(10))
  await transport.flush()

  assert.equal(calls.length, 1)
  assert.equal(calls[0]!.url, '/api/analytics/collect')
  assert.equal(calls[0]!.init?.method, 'POST')
  assert.equal(calls[0]!.init?.credentials, 'same-origin')
  assert.equal(calls[0]!.init?.keepalive, true)
  assert.deepEqual(calls[0]!.init?.headers, { 'Content-Type': 'application/json' })
  assert.equal(bodyEvents(calls[0]!).length, 10)
  assert.equal(transport.size(), 0)
  assert.equal(manual.pendingCount(), 0)
})

test('不足阈值时 5 秒定时 flush', async () => {
  const manual = createManualTimers()
  const { calls, fetchImpl } = createFetch(async () => ({ ok: true, status: 200 }))
  const transport = createAnalyticsTransport({
    fetchImpl,
    timers: manual.timers,
    sleep: async () => {},
    flushIntervalMs: 5000,
  })

  transport.enqueue(event(1))
  assert.equal(calls.length, 0)
  assert.equal(manual.pendingCount(), 1)
  assert.equal(manual.scheduled[0]!.delay, 5000)

  manual.runNext()
  await transport.flush()
  assert.equal(calls.length, 1)
  assert.equal(bodyEvents(calls[0]!).length, 1)
})

test('单批最多 20 条，超过则拆成多次请求', async () => {
  const manual = createManualTimers()
  const { calls, fetchImpl } = createFetch(async () => ({ ok: true, status: 200 }))
  const transport = createAnalyticsTransport({
    fetchImpl,
    timers: manual.timers,
    sleep: async () => {},
    flushThreshold: 100,
  })

  for (let i = 1; i <= 25; i++) transport.enqueue(event(i))
  await transport.flush()

  assert.equal(calls.length, 2)
  assert.deepEqual(calls.map((call) => bodyEvents(call).length), [20, 5])
  const flattened = calls.flatMap((call) => bodyEvents(call) as AnalyticsEvent[])
  assert.equal(flattened[0]!.eventId, uuid(1))
  assert.equal(flattened[24]!.eventId, uuid(25))
  assert.equal(transport.size(), 0)
})

// ---------------------------------------------------------------- 重试 / 降级

test('网络/5xx 失败重试 2 次并指数退避，成功即停止', async () => {
  const delays: number[] = []
  const { calls, fetchImpl } = createFetch((_url, _init, index) => {
    if (index < 2) throw new Error('network down')
    return { ok: true, status: 200 }
  })
  const transport = createAnalyticsTransport({
    fetchImpl,
    timers: createManualTimers().timers,
    sleep: async (ms) => {
      delays.push(ms)
    },
    maxRetries: 2,
    retryBaseDelayMs: 100,
    flushThreshold: 100,
  })

  transport.enqueue(event(1))
  await transport.flush()

  assert.equal(calls.length, 3)
  assert.deepEqual(delays, [100, 200])
  assert.equal(transport.size(), 0)
})

test('4xx（非 408/429）不重试，直接丢弃', async () => {
  const delays: number[] = []
  const { calls, fetchImpl } = createFetch(() => ({ ok: false, status: 400 }))
  const transport = createAnalyticsTransport({
    fetchImpl,
    timers: createManualTimers().timers,
    sleep: async (ms) => {
      delays.push(ms)
    },
    maxRetries: 2,
    retryBaseDelayMs: 100,
    flushThreshold: 100,
  })

  transport.enqueue(event(1))
  await transport.flush()

  assert.equal(calls.length, 1)
  assert.equal(delays.length, 0)
  assert.equal(transport.size(), 0)
})

test('429 可重试；重试耗尽后丢弃并尝试 sendBeacon 兜底一次', async () => {
  const delays: number[] = []
  const { calls, fetchImpl } = createFetch(() => ({ ok: false, status: 500 }))
  const beacons: Array<{ url: string; data: BodyInit }> = []
  const sendBeaconImpl: SendBeaconLike = (url, data) => {
    beacons.push({ url, data })
    return true
  }
  const transport = createAnalyticsTransport({
    fetchImpl,
    sendBeaconImpl,
    timers: createManualTimers().timers,
    sleep: async (ms) => {
      delays.push(ms)
    },
    maxRetries: 2,
    retryBaseDelayMs: 10,
    flushThreshold: 100,
  })

  transport.enqueue(event(1))
  await transport.flush()

  assert.equal(calls.length, 3)
  assert.deepEqual(delays, [10, 20])
  assert.equal(beacons.length, 1)
  assert.equal(beacons[0]!.url, '/api/analytics/collect')
  assert.ok(beacons[0]!.data instanceof Blob)
  assert.equal(transport.size(), 0)
})

test('429 会重试并在下一次成功后停止', async () => {
  const delays: number[] = []
  const { calls, fetchImpl } = createFetch((_url, _init, index) => {
    if (index === 0) return { ok: false, status: 429 }
    return { ok: true, status: 200 }
  })
  const transport = createAnalyticsTransport({
    fetchImpl,
    timers: createManualTimers().timers,
    sleep: async (ms) => {
      delays.push(ms)
    },
    retryBaseDelayMs: 50,
    flushThreshold: 100,
  })

  transport.enqueue(event(1))
  await transport.flush()
  assert.equal(calls.length, 2)
  assert.deepEqual(delays, [50])
})

test('pagehide 卸载 flush：只试一次，不等待重试，失败后 beacon 兜底', async () => {
  const delays: number[] = []
  const { calls, fetchImpl } = createFetch(() => Promise.reject(new Error('offline')))
  const beacons: string[] = []
  const transport = createAnalyticsTransport({
    fetchImpl,
    sendBeaconImpl: (url) => {
      beacons.push(url)
      return true
    },
    timers: createManualTimers().timers,
    sleep: async (ms) => {
      delays.push(ms)
    },
    maxRetries: 2,
    retryBaseDelayMs: 100,
    flushThreshold: 100,
  })

  transport.enqueue(event(1))
  await transport.flush({ unload: true })

  assert.equal(calls.length, 1)
  assert.equal(delays.length, 0)
  assert.equal(beacons.length, 1)
  assert.equal(beacons[0], '/api/analytics/collect')
  assert.equal(transport.size(), 0)
})

test('fetch 不可用时直接使用 sendBeacon', async () => {
  const beacons: string[] = []
  const transport = createAnalyticsTransport({
    fetchImpl: null,
    sendBeaconImpl: (url) => {
      beacons.push(url)
      return true
    },
    timers: createManualTimers().timers,
    flushThreshold: 100,
  })

  transport.enqueue(event(1))
  await transport.flush()

  assert.equal(beacons.length, 1)
  assert.equal(transport.size(), 0)
})

// ---------------------------------------------------------------- 退出 / 清空

test('隐私闸门关闭或 clear 后不发并清空队列', async () => {
  let allowed = true
  const { calls, fetchImpl } = createFetch(async () => ({ ok: true, status: 200 }))
  const manual = createManualTimers()
  const transport = createAnalyticsTransport({
    canSend: () => allowed,
    fetchImpl,
    timers: manual.timers,
    sleep: async () => {},
    flushThreshold: 100,
  })

  transport.enqueue(event(1))
  assert.equal(transport.size(), 1)
  transport.clear()
  assert.equal(transport.size(), 0)
  assert.equal(manual.pendingCount(), 0)
  await transport.flush()
  assert.equal(calls.length, 0)

  allowed = false
  transport.enqueue(event(2))
  assert.equal(transport.size(), 0)
  transport.clear()
  await transport.flush()
  assert.equal(calls.length, 0)

  // 已在队列中的事件遇到闸门关闭也会被清空
  allowed = true
  transport.enqueue(event(3))
  assert.equal(transport.size(), 1)
  allowed = false
  await transport.flush()
  assert.equal(calls.length, 0)
  assert.equal(transport.size(), 0)
})

test('退出 clear 会中止进行中的重试（不发送后续请求、不等待退避）', async () => {
  let attempts = 0
  let resolveFirst!: () => void
  const fetchImpl: FetchLike = async () => {
    attempts++
    if (attempts === 1) {
      return await new Promise((resolve) => {
        resolveFirst = () => resolve({ ok: false, status: 500 })
      })
    }
    return { ok: true, status: 200 }
  }
  const delays: number[] = []
  const transport = createAnalyticsTransport({
    fetchImpl,
    timers: createManualTimers().timers,
    sleep: async (ms) => {
      delays.push(ms)
    },
    maxRetries: 2,
    retryBaseDelayMs: 100,
    flushThreshold: 100,
  })

  transport.enqueue(event(1))
  const pending = transport.flush()
  await Promise.resolve()
  transport.clear()
  resolveFirst()
  await pending

  assert.equal(attempts, 1)
  assert.deepEqual(delays, [])
  assert.equal(transport.size(), 0)
})
