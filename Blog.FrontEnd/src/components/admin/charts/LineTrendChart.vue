<script setup lang="ts">
import { computed } from 'vue'
import type { EChartsCoreOption } from 'echarts/core'
import EChartCanvas from './EChartCanvas.vue'
import { useChartTheme } from './useChartTheme'
import { chartMotion, useReducedMotion } from './chartMotion'
import { formatNumber } from '@/utils/analyticsFormat'

interface LineSeries {
  key: string
  name: string
  values: number[]
  color?: string
}

const props = withDefaults(
  defineProps<{
    labels: string[]
    series: LineSeries[]
    unit?: string
    height?: number
  }>(),
  { unit: '次', height: 280 },
)

const palette = useChartTheme()
const reducedMotion = useReducedMotion()

const colors = computed(() =>
  props.series.map((s, i) => s.color ?? palette.value.series[i % palette.value.series.length]),
)

const option = computed<EChartsCoreOption>(() => {
  const p = palette.value
  const color = colors.value
  return {
    ...chartMotion(reducedMotion.value, 'line'),
    color,
    grid: { left: 8, right: 18, top: 36, bottom: 4, containLabel: true },
    tooltip: {
      trigger: 'axis',
      confine: true,
      axisPointer: { type: 'line' },
      backgroundColor: p.raised,
      borderColor: p.border,
      textStyle: { color: p.text, fontSize: 12 },
      valueFormatter: (value: unknown) => formatNumber(Number(value)),
    },
    legend: {
      top: 0,
      left: 0,
      icon: 'roundRect',
      itemWidth: 10,
      itemHeight: 10,
      textStyle: { color: p.textMuted, fontSize: 12 },
    },
    xAxis: {
      type: 'category',
      data: props.labels,
      boundaryGap: false,
      axisLine: { lineStyle: { color: p.border } },
      axisTick: { show: false },
      axisLabel: { color: p.textSubtle, fontSize: 11, hideOverlap: true },
    },
    yAxis: {
      type: 'value',
      min: 0,
      minInterval: 1,
      axisLine: { show: false },
      axisTick: { show: false },
      splitLine: { lineStyle: { color: p.border, type: 'dashed' } },
      axisLabel: {
        color: p.textSubtle,
        fontSize: 11,
        formatter: (value: number) => formatNumber(value),
      },
    },
    series: props.series.map((s, i) => ({
      id: s.key,
      name: s.name,
      type: 'line',
      data: s.values,
      showSymbol: props.labels.length <= 2,
      symbol: 'circle',
      symbolSize: 6,
      smooth: false,
      connectNulls: false,
      lineStyle: { width: 2, color: color[i] },
      itemStyle: { color: color[i] },
      emphasis: { focus: 'series' },
      areaStyle: i === 0 ? { color: color[i], opacity: 0.08 } : undefined,
    })),
    aria: { enabled: true },
  }
})

const summary = computed(() => {
  if (props.labels.length === 0 || props.series.length === 0) return '暂无趋势数据'
  const parts = props.series.map((s) => {
    if (s.values.length === 0) return `${s.name} 暂无数据`
    let max = -Infinity
    let maxIdx = 0
    s.values.forEach((v, i) => {
      if (v > max) {
        max = v
        maxIdx = i
      }
    })
    return `${s.name}最高 ${formatNumber(max)}（${props.labels[maxIdx] ?? ''}）`
  })
  return `${props.labels[0]} 至 ${props.labels[props.labels.length - 1]}，共 ${props.labels.length} 个数据点；${parts.join('；')}。`
})
</script>

<template>
  <EChartCanvas :option="option" :summary="summary" :height="height" />
</template>
