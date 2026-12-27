/**
 * 懒加载 ECharts 注册模块：只有后台看板图表真正挂载时才下载对应 chunk。
 * 同一个 chunk 只加载一次（Promise 记忆）。
 */
import type { EChartsType } from 'echarts/core'

type EChartsSetupModule = typeof import('./echartsSetup')

let modulePromise: Promise<EChartsSetupModule> | null = null

export function loadECharts(): Promise<EChartsSetupModule> {
  if (!modulePromise) modulePromise = import('./echartsSetup')
  return modulePromise
}

/** 图表实例类型（仅类型引用，不产生运行时导入） */
export type ChartInstance = EChartsType
