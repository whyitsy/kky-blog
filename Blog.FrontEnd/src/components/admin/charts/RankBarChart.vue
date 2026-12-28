<script setup lang="ts">
import { computed } from 'vue'
import type { EChartsCoreOption } from 'echarts/core'
import EChartCanvas from './EChartCanvas.vue'
import { useChartTheme } from './useChartTheme'
import { chartMotion, useReducedMotion } from './chartMotion'
import { formatCompact, formatNumber, truncateLabel } from '@/utils/analyticsFormat'

interface RankBarItem {
  name: string
  value: number
}

const props = withDefaults(
  defineProps<{
    items: RankBarItem[]
    /** 横向条形（排名默认）或纵向柱状（时间序列/直方图） */
    horizontal?: boolean
    unit?: string
    height?: number
    color?: string
    /** 轴标签截断长度（完整名称在 tooltip 中） */
    labelMax?: number
  }>(),
  { horizontal: true, unit: '次', height: 280, labelMax: 14 },
)

const palette = useChartTheme()
const reducedMotion = useReducedMotion()

const option = computed<EChartsCoreOption>(() => {
  const p = palette.value
  const barColor = props.color ?? p.brand
  const names = props.items.map((i) => i.name)
  const values = props.items.map((i) => i.value)
  const axisLabel = {
    color: p.textSubtle,
    fontSize: 11,
    formatter: (value: string) => truncateLabel(value, props.labelMax),
  }
  const valueAxis = {
    type: 'value',
    min: 0,
    minInterval: 1,
    axisLine: { show: false },
    axisTick: { show: false },
    splitLine: { lineStyle: { color: p.border, type: 'dashed' } },
    axisLabel: { color: p.textSubtle, fontSize: 11, formatter: (v: number) => formatCompact(v) },
  }
  const tooltip = {
    trigger: 'axis',
    confine: true,
    axisPointer: { type: 'shadow' },
    backgroundColor: p.raised,
    borderColor: p.border,
    textStyle: { color: p.text, fontSize: 12 },
    valueFormatter: (v: unknown) => `${formatNumber(Number(v))} ${props.unit}`,
  }

  if (props.horizontal) {
    return {
      ...chartMotion(reducedMotion.value, 'bar'),
      grid: { left: 8, right: 52, top: 8, bottom: 8, containLabel: true },
      tooltip,
      xAxis: valueAxis,
      yAxis: {
        type: 'category',
        inverse: true,
        data: names,
        axisLine: { lineStyle: { color: p.border } },
        axisTick: { show: false },
        axisLabel,
      },
      series: [
        {
          id: 'rank-bar',
          type: 'bar',
          data: values,
          barMaxWidth: 18,
          itemStyle: { color: barColor, borderRadius: [0, 4, 4, 0] },
          label: {
            show: true,
            position: 'right',
            color: p.textMuted,
            fontSize: 11,
            formatter: (params: { value?: unknown }) => formatNumber(Number(params.value)),
          },
          emphasis: { itemStyle: { color: barColor, opacity: 0.85 } },
        },
      ],
      aria: { enabled: true },
    }
  }

  return {
    ...chartMotion(reducedMotion.value, 'bar'),
    grid: { left: 8, right: 16, top: 20, bottom: 4, containLabel: true },
    tooltip,
    xAxis: {
      type: 'category',
      data: names,
      axisLine: { lineStyle: { color: p.border } },
      axisTick: { show: false },
      axisLabel,
    },
    yAxis: valueAxis,
    series: [
      {
        id: 'rank-bar',
        type: 'bar',
        data: values,
        barMaxWidth: 26,
        itemStyle: { color: barColor, borderRadius: [4, 4, 0, 0] },
        label: {
          show: values.length <= 12,
          position: 'top',
          color: p.textMuted,
          fontSize: 11,
          formatter: (params: { value?: unknown }) => formatNumber(Number(params.value)),
        },
        emphasis: { itemStyle: { color: barColor, opacity: 0.85 } },
      },
    ],
    aria: { enabled: true },
  }
})

const summary = computed(() => {
  if (props.items.length === 0) return '暂无数据'
  let top = props.items[0]
  let total = 0
  for (const item of props.items) {
    total += item.value
    if (item.value > top.value) top = item
  }
  return `共 ${props.items.length} 项，合计 ${formatNumber(total)} ${props.unit}；最高为「${top.name}」（${formatNumber(top.value)} ${props.unit}）。`
})
</script>

<template>
  <EChartCanvas :option="option" :summary="summary" :height="height" />
</template>
