<script setup lang="ts">
import { computed } from 'vue'
import type { EChartsCoreOption } from 'echarts/core'
import EChartCanvas from './EChartCanvas.vue'
import { useChartTheme } from './useChartTheme'
import { chartMotion, useReducedMotion } from './chartMotion'
import { formatNumber, pad2 } from '@/utils/analyticsFormat'

interface HeatCell {
  /** 1=周一 … 7=周日 */
  weekday: number
  hour: number
  value: number
}

const props = withDefaults(
  defineProps<{
    cells: HeatCell[]
    height?: number
  }>(),
  { height: 300 },
)

const WEEKDAYS = ['周一', '周二', '周三', '周四', '周五', '周六', '周日']
const HOURS = Array.from({ length: 24 }, (_, hour) => `${pad2(hour)}时`)

const palette = useChartTheme()
const reducedMotion = useReducedMotion()
const maxValue = computed(() => props.cells.reduce((max, cell) => Math.max(max, cell.value), 0))

const option = computed<EChartsCoreOption>(() => {
  const p = palette.value
  return {
    ...chartMotion(reducedMotion.value, 'heatmap'),
    grid: { left: 8, right: 16, top: 12, bottom: 48, containLabel: true },
    tooltip: {
      trigger: 'item',
      confine: true,
      backgroundColor: p.raised,
      borderColor: p.border,
      textStyle: { color: p.text, fontSize: 12 },
      formatter: (params: unknown) => {
        const q = params as { value?: [number, number, number] }
        const value = q.value ?? [0, 0, 0]
        const weekday = WEEKDAYS[value[1]] ?? ''
        return `${weekday} ${pad2(value[0])}:00 · ${formatNumber(value[2])} 次页面浏览`
      },
    },
    xAxis: {
      type: 'category',
      data: HOURS,
      splitArea: { show: false },
      axisLine: { show: false },
      axisTick: { show: false },
      axisLabel: { color: p.textSubtle, fontSize: 10, interval: 2 },
    },
    yAxis: {
      type: 'category',
      data: WEEKDAYS,
      inverse: true,
      axisLine: { show: false },
      axisTick: { show: false },
      axisLabel: { color: p.textSubtle, fontSize: 11 },
    },
    visualMap: {
      min: 0,
      max: Math.max(1, maxValue.value),
      calculable: false,
      orient: 'horizontal',
      left: 'center',
      bottom: 4,
      itemWidth: 10,
      itemHeight: 80,
      textStyle: { color: p.textSubtle, fontSize: 11 },
      inRange: { color: [p.raised, p.brand] },
    },
    series: [
      {
        id: 'heatmap',
        type: 'heatmap',
        data: props.cells.map((cell) => [cell.hour, cell.weekday - 1, cell.value]),
        label: { show: false },
        itemStyle: { borderColor: p.surface, borderWidth: 2 },
        emphasis: { itemStyle: { borderColor: p.text, borderWidth: 1 } },
        progressive: 0,
      },
    ],
    aria: { enabled: true },
  }
})

const summary = computed(() => {
  if (props.cells.length === 0 || maxValue.value <= 0) return '暂无活跃时段数据'
  let peak: HeatCell | null = null
  let total = 0
  for (const cell of props.cells) {
    total += cell.value
    if (!peak || cell.value > peak.value) peak = cell
  }
  if (!peak) return '暂无活跃时段数据'
  return `共记录 ${formatNumber(total)} 次页面浏览；最活跃时段为 ${WEEKDAYS[peak.weekday - 1] ?? ''} ${pad2(peak.hour)}:00（${formatNumber(peak.value)} 次）。时区按站点时区统计。`
})
</script>

<template>
  <EChartCanvas :option="option" :summary="summary" :height="height" />
</template>
