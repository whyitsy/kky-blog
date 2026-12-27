import { computed, inject, provide, ref, type ComputedRef, type InjectionKey, type Ref } from 'vue'
import { resolvePresetRange } from '@/utils/analyticsFormat'

export interface AnalyticsRange {
  from: string
  to: string
}

export interface AnalyticsContext {
  /** 当前时间范围（来自 URL query；页签只读） */
  range: ComputedRef<AnalyticsRange>
  /** 点击「刷新」时自增，所有页签监听它重新请求 */
  refreshKey: Ref<number>
  /** 是否展示上一周期对比（仅总览影响 KPI 环比显示） */
  compareEnabled: ComputedRef<boolean>
}

export const ANALYTICS_CONTEXT_KEY: InjectionKey<AnalyticsContext> = Symbol('analytics-context')

export function provideAnalyticsContext(ctx: AnalyticsContext): void {
  provide(ANALYTICS_CONTEXT_KEY, ctx)
}

/** 获取外壳提供的时间范围/刷新上下文；单独挂载页签组件时退回默认最近 30 天 */
export function useAnalyticsContext(): AnalyticsContext {
  const injected = inject(ANALYTICS_CONTEXT_KEY, null)
  if (injected) return injected

  const fallback = resolvePresetRange(30)
  return {
    range: computed(() => fallback),
    refreshKey: ref(0),
    compareEnabled: computed(() => true),
  }
}
