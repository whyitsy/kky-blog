import { onBeforeUnmount, onMounted, ref, shallowRef, watch, type Ref, type ShallowRef, type WatchSource } from 'vue'
import { errorMessageOf } from '@/utils/analyticsFormat'

/** AbortController 取消产生的错误：不是失败，不应展示错误态 */
export function isAbortError(e: unknown): boolean {
  return (
    (typeof DOMException !== 'undefined' && e instanceof DOMException && e.name === 'AbortError') ||
    (typeof e === 'object' && e !== null && (e as { name?: string }).name === 'AbortError')
  )
}

export interface AnalyticsQuery<T> {
  data: ShallowRef<T | null>
  loading: Ref<boolean>
  /** 最近一次失败文案；失败时保留旧 data（页面继续显示旧数据 + 错误条 + 重试） */
  error: Ref<string>
  lastUpdated: Ref<Date | null>
  reload: () => void
}

/**
 * 看板页签的数据请求组合式函数：
 * - 依赖变化时中止上一个请求（AbortController）并只接受最新一次响应（防竞态）；
 * - 失败保留旧数据并提供 reload；卸载时清理；
 * - 不做全局缓存（页面级即可，后端聚合接口自带短缓存）。
 */
export function useAnalyticsQuery<T>(
  fetcher: (signal: AbortSignal) => Promise<T>,
  sources: WatchSource[],
): AnalyticsQuery<T> {
  const data = shallowRef<T | null>(null) as ShallowRef<T | null>
  const loading = ref(false)
  const error = ref('')
  const lastUpdated = ref<Date | null>(null)

  let controller: AbortController | null = null
  let seq = 0
  let mounted = false
  let stopWatch: (() => void) | null = null

  async function run(): Promise<void> {
    controller?.abort()
    controller = new AbortController()
    const current = ++seq
    loading.value = true
    error.value = ''
    try {
      const result = await fetcher(controller.signal)
      if (current !== seq) return
      data.value = result
      lastUpdated.value = new Date()
    } catch (e) {
      if (current !== seq || isAbortError(e)) return
      error.value = errorMessageOf(e)
    } finally {
      if (current === seq) loading.value = false
    }
  }

  stopWatch = watch(sources, () => {
    if (mounted) void run()
  })

  onMounted(() => {
    mounted = true
    void run()
  })

  onBeforeUnmount(() => {
    mounted = false
    stopWatch?.()
    stopWatch = null
    controller?.abort()
    controller = null
  })

  return {
    data,
    loading,
    error,
    lastUpdated,
    reload: () => {
      if (mounted) void run()
    },
  }
}
