<script setup lang="ts">
/**
 * ECharts 薄封装：
 * - 只在挂载后动态 import echartsSetup（按需注册的 chunk，不进公开站主包）；
 * - 只创建一个实例，option 变化 setOption（notMerge），不重建；
 * - ResizeObserver 跟随容器宽度，卸载时 dispose；
 * - 容器 role="img" + aria-label + 可见文本摘要；加载中显示骨架，失败给出文字兜底。
 */
import { onBeforeUnmount, onMounted, ref, watch } from 'vue'
import type { EChartsCoreOption } from 'echarts/core'
import type { ChartInstance } from './echartsLoader'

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
let chart: ChartInstance | null = null
let observer: ResizeObserver | null = null
let disposed = false

function applyOption(option: EChartsCoreOption): void {
  if (chart && !disposed) chart.setOption(option, { notMerge: true })
}

function resize(): void {
  if (chart && !disposed) chart.resize()
}

onMounted(async () => {
  try {
    const { loadECharts } = await import('./echartsLoader')
    const mod = await loadECharts()
    if (disposed || !target.value) return
    chart = mod.init(target.value, undefined, { renderer: 'canvas' })
    applyOption(props.option)
    ready.value = true
    if (typeof ResizeObserver !== 'undefined') {
      observer = new ResizeObserver(() => resize())
      observer.observe(target.value)
    }
  } catch {
    failed.value = true
  }
})

watch(
  () => props.option,
  (option) => applyOption(option),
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
        role="img"
        :aria-label="summary"
      />
      <div v-if="!ready && !failed" class="chart-loading" aria-hidden="true">
        <span class="chart-loading-bar shimmer" />
        <span class="chart-loading-bar shimmer" />
        <span class="chart-loading-bar shimmer" />
      </div>
      <p v-if="failed" class="chart-failed" role="alert">
        图表组件加载失败，请切换到「表格」查看数据或稍后重试。
      </p>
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
</style>
