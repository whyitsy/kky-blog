<script setup lang="ts">
/**
 * ECharts 薄封装：
 * - 只在挂载后动态 import echartsSetup（按需注册的 chunk，不进公开站主包）；
 * - 只创建一个实例，option 变化 setOption，不重建：
 *   首次 notMerge，后续使用合并 + replaceMerge: ['series']，系列的 id 不变时
 *   ECharts 会复用旧系列并播放数据/主题更新动画，同时保证减少系列时旧系列不残留；
 * - 尊重 prefers-reduced-motion: reduce（JS 侧关闭动画/时长 0，系统偏好切换时重应用 option）；
 * - ResizeObserver 跟随容器宽度，卸载时 dispose；
 * - 容器 role="img" + aria-label + 可见文本摘要；加载中显示骨架，失败给出文字兜底。
 */
import { onBeforeUnmount, onMounted, ref, watch } from 'vue'
import type { EChartsCoreOption } from 'echarts/core'
import type { ChartInstance } from './echartsLoader'
import { useReducedMotion, withReducedMotion } from './chartMotion'

const props = withDefaults(
  defineProps<{
    option: EChartsCoreOption
    /** 图表文本摘要（读屏与“表格视图”外的可读兜底） */
    summary: string
    height?: number
  }>(),
  { height: 280 },
)

const target = ref<HTMLDivElement | null>(null)
const ready = ref(false)
const failed = ref(false)
const reducedMotion = useReducedMotion()
let chart: ChartInstance | null = null
let observer: ResizeObserver | null = null
let disposed = false
let applied = false
/**
 * 上次 resize 时的容器尺寸。
 * ResizeObserver 在 observe() 后会立刻回调一次（尺寸并未变化）；此时若直接调用
 * chart.resize()，ECharts 会把首屏刚启动的初始动画直接收束到终态 —— 表现为
 * “图表没有入场动画”。因此只有尺寸真的变化时才 resize。
 */
let lastWidth = 0
let lastHeight = 0

function applyOption(option: EChartsCoreOption): void {
  if (!chart || disposed) return
  const next = withReducedMotion(option, reducedMotion.value)
  if (!applied) {
    // 首次渲染：完整初始化（播放初始动画）
    chart.setOption(next, { notMerge: true })
    applied = true
    return
  }
  // 更新：合并模式保留系列实例以播放更新动画；系列带稳定 id 时 replaceMerge 会复用匹配的系列并删除多余旧系列
  chart.setOption(next, { notMerge: false, replaceMerge: ['series'] })
}

function resize(): void {
  if (chart && !disposed) chart.resize()
}

function resizeIfNeeded(): void {
  if (!chart || disposed || !target.value) return
  const width = target.value.clientWidth
  const height = target.value.clientHeight
  if (Math.abs(width - lastWidth) < 1 && Math.abs(height - lastHeight) < 1) return
  lastWidth = width
  lastHeight = height
  resize()
}

onMounted(async () => {
  try {
    const { loadECharts } = await import('./echartsLoader')
    const mod = await loadECharts()
    if (disposed || !target.value) return
    chart = mod.init(target.value, undefined, { renderer: 'canvas' })
    // 记录初始化时 ECharts 实际测得的尺寸，供 ResizeObserver 判断“是否真的变了”
    lastWidth = target.value.clientWidth
    lastHeight = target.value.clientHeight
    applyOption(props.option)
    ready.value = true
    if (typeof ResizeObserver !== 'undefined') {
      observer = new ResizeObserver(() => resizeIfNeeded())
      observer.observe(target.value)
    }
  } catch {
    failed.value = true
  }
})

watch(
  [() => props.option, reducedMotion],
  ([option]) => applyOption(option),
  { deep: true },
)

onBeforeUnmount(() => {
  disposed = true
  observer?.disconnect()
  observer = null
  chart?.dispose()
  chart = null
})
</script>

<template>
  <div class="chart-canvas">
    <div class="chart-target-wrap" :style="{ height: `${height}px` }">
      <div
        ref="target"
        class="chart-target"
        :class="{ 'is-ready': ready }"
        role="img"
        :aria-label="summary"
      />
      <Transition name="chart-fade">
        <div v-if="!ready && !failed" class="chart-loading" aria-hidden="true">
          <span class="chart-loading-bar shimmer" />
          <span class="chart-loading-bar shimmer" />
          <span class="chart-loading-bar shimmer" />
        </div>
      </Transition>
      <Transition name="chart-fade">
        <p v-if="failed" class="chart-failed" role="alert">
          图表组件加载失败，请切换到「表格」查看数据或稍后重试。
        </p>
      </Transition>
    </div>
    <p v-if="!failed" class="chart-summary">{{ summary }}</p>
  </div>
</template>

<style scoped>
.chart-canvas {
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  min-width: 0;
}

.chart-target-wrap {
  position: relative;
  width: 100%;
  min-width: 0;
}

.chart-target {
  width: 100%;
  height: 100%;
  opacity: 0;
  transition: opacity 220ms ease;
}
.chart-target.is-ready {
  opacity: 1;
}

.chart-loading {
  position: absolute;
  inset: 0;
  display: flex;
  align-items: flex-end;
  justify-content: space-around;
  gap: var(--space-2);
  padding: var(--space-4) var(--space-6) var(--space-6);
  pointer-events: none;
}

.chart-loading-bar {
  flex: 1;
  max-width: 42px;
  border-radius: var(--radius-sm) var(--radius-sm) 0 0;
  background: var(--bg-raised);
  border: 1px solid var(--border-subtle);
}
.chart-loading-bar:nth-child(1) {
  height: 40%;
}
.chart-loading-bar:nth-child(2) {
  height: 68%;
}
.chart-loading-bar:nth-child(3) {
  height: 52%;
}

.chart-failed {
  position: absolute;
  inset: 0;
  display: grid;
  place-items: center;
  margin: 0;
  padding: var(--space-4);
  text-align: center;
  font: var(--text-caption);
  color: var(--text-muted);
}

.chart-summary {
  margin: 0;
  font: var(--text-caption);
  color: var(--text-subtle);
  line-height: 1.6;
  overflow-wrap: anywhere;
}

/* 加载层/失败态的柔和切换（只动 opacity，不引起布局跳动） */
.chart-fade-enter-active,
.chart-fade-leave-active {
  transition: opacity 180ms ease;
}
.chart-fade-enter-from,
.chart-fade-leave-to {
  opacity: 0;
}

@media (prefers-reduced-motion: reduce) {
  .chart-target {
    opacity: 1;
    transition: none;
  }
  .chart-fade-enter-active,
  .chart-fade-leave-active {
    transition: none;
  }
}
</style>
