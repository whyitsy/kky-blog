/**
 * 看板图表的统一动效配置：
 * - 初次渲染：700–850ms，数据渐入/线段绘制/条形生长/饼图展开；
 * - 数据或主题更新：420–500ms，使用 ECharts 的更新动画（要求系列保持同一个 id，
 *   这样 EChartCanvas 用 replaceMerge 合并时才能复用旧系列并播放更新动画）；
 * - `prefers-reduced-motion: reduce`：JS 侧直接关闭动画（时长 0），与全局 CSS 降级一致。
 *
 * 这里只放纯配置（不引入 echarts 运行时），不会把 ECharts 拉进公开站入口包。
 */
import type { EChartsCoreOption } from 'echarts/core'
import { ref, type Ref } from 'vue'

/** 图表形态：只影响动效节奏，不改变图形语义 */
export type ChartMotionKind = 'line' | 'bar' | 'pie' | 'heatmap' | 'funnel'

type ChartAnimationEasing = NonNullable<EChartsCoreOption['animationEasing']>

export interface ChartMotionConfig {
  animation: boolean
  animationDuration: number
  animationDurationUpdate: number
  animationEasing: ChartAnimationEasing
  animationEasingUpdate: ChartAnimationEasing
  animationDelay?: (index: number) => number
  animationDelayUpdate?: (index: number) => number
}

const REDUCED_MOTION_QUERY = '(prefers-reduced-motion: reduce)'

function mediaQuery(): MediaQueryList | null {
  if (typeof window === 'undefined' || typeof window.matchMedia !== 'function') return null
  return window.matchMedia(REDUCED_MOTION_QUERY)
}

/** 读取当前系统的“减少动效”偏好（SSR / 不支持 matchMedia 时视为不减少） */
export function prefersReducedMotion(): boolean {
  return mediaQuery()?.matches ?? false
}

// 多个图表共享一个响应式状态，避免每个图表都注册一份 matchMedia 监听。
const reducedMotion = ref(false)
let bound = false

function bindReducedMotion(): void {
  if (bound) return
  const query = mediaQuery()
  if (!query) return
  bound = true
  reducedMotion.value = query.matches
  const onChange = (event: MediaQueryListEvent): void => {
    reducedMotion.value = event.matches
  }
  if (typeof query.addEventListener === 'function') query.addEventListener('change', onChange)
  else if (typeof query.addListener === 'function') query.addListener(onChange)
}

/** 响应式读取 prefers-reduced-motion；系统偏好变化时图表会重新应用 option（瞬时切换，无动画） */
export function useReducedMotion(): Ref<boolean> {
  bindReducedMotion()
  return reducedMotion
}

/** 生成 ECharts 顶层动画配置（按形态区分初始时长/缓动/条形依次生长延迟） */
export function chartMotion(reduced: boolean, kind: ChartMotionKind = 'line'): ChartMotionConfig {
  if (reduced) {
    return {
      animation: false,
      animationDuration: 0,
      animationDurationUpdate: 0,
      animationEasing: 'linear',
      animationEasingUpdate: 'linear',
    }
  }

  switch (kind) {
    case 'bar':
      return {
        animation: true,
        animationDuration: 700,
        animationDurationUpdate: 450,
        animationEasing: 'cubicOut',
        animationEasingUpdate: 'cubicInOut',
        // 条形/柱子按顺序渐入，长列表封顶避免尾部太慢
        animationDelay: (index: number) => Math.min(index * 32, 256),
        animationDelayUpdate: (index: number) => Math.min(index * 12, 96),
      }
    case 'pie':
      return {
        animation: true,
        animationDuration: 820,
        animationDurationUpdate: 480,
        animationEasing: 'cubicOut',
        animationEasingUpdate: 'cubicInOut',
      }
    case 'funnel':
      return {
        animation: true,
        animationDuration: 800,
        animationDurationUpdate: 460,
        animationEasing: 'cubicOut',
        animationEasingUpdate: 'cubicInOut',
      }
    case 'heatmap':
      return {
        animation: true,
        animationDuration: 640,
        animationDurationUpdate: 420,
        animationEasing: 'cubicOut',
        animationEasingUpdate: 'cubicInOut',
      }
    case 'line':
    default:
      return {
        animation: true,
        animationDuration: 820,
        animationDurationUpdate: 480,
        animationEasing: 'cubicOut',
        animationEasingUpdate: 'cubicInOut',
      }
  }
}

/**
 * 在应用 option 前统一兜底“减少动效”偏好：即使某个图表漏传动画配置，
 * 只要 EChartCanvas 检测到 reduce，也会关掉动画（首次渲染与更新都瞬时完成）。
 */
export function withReducedMotion(option: EChartsCoreOption, reduced: boolean): EChartsCoreOption {
  if (!reduced) return option
  return {
    ...option,
    animation: false,
    animationDuration: 0,
    animationDurationUpdate: 0,
    animationDelay: undefined,
    animationDelayUpdate: undefined,
  }
}
