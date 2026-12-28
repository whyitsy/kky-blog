<script setup lang="ts">
import { computed } from 'vue'
import type { EChartsCoreOption } from 'echarts/core'
import EChartCanvas from './EChartCanvas.vue'
import { useChartTheme } from './useChartTheme'
import { chartMotion, useReducedMotion } from './chartMotion'
import { formatNumber, formatPercent, topNAndOther } from '@/utils/analyticsFormat'

interface ShareItem {
  name: string
  value: number
}

const props = withDefaults(
  defineProps<{
    items: ShareItem[]
    unit?: string
    height?: number
    /** 环形 ≤5 类 + 其他 */
    maxSlices?: number
  }>(),
  { unit: '次', height: 280, maxSlices: 5 },
)

const palette = useChartTheme()
const reducedMotion = useReducedMotion()

const merged = computed(() => topNAndOther(props.items, props.maxSlices))
const total = computed(() => merged.value.reduce((acc, item) => acc + item.value, 0))

const option = computed<EChartsCoreOption>(() => {
  const p = palette.value
  return {
    ...chartMotion(reducedMotion.value, 'pie'),
    color: p.series,
    tooltip: {
      trigger: 'item',
      confine: true,
      backgroundColor: p.raised,
      borderColor: p.border,
      textStyle: { color: p.text, fontSize: 12 },
      formatter: (params: unknown) => {
        const q = params as { name?: string; value?: number; percent?: number }
        return `${q.name ?? ''}<br/>${formatNumber(q.value ?? 0)} ${props.unit}（${q.percent ?? 0}%）`
      },
    },
    legend: {
      type: 'scroll',
      bottom: 0,
      icon: 'circle',
      itemWidth: 8,
      itemHeight: 8,
      textStyle: { color: p.textMuted, fontSize: 12 },
      pageTextStyle: { color: p.textSubtle },
      pageIconColor: p.brand,
      pageIconInactiveColor: p.border,
    },
    series: [
      {
        id: 'share',
        type: 'pie',
        animationType: 'scale',
        radius: ['46%', '70%'],
        center: ['50%', '43%'],
        avoidLabelOverlap: true,
        label: { show: false },
        labelLine: { show: false },
        itemStyle: { borderColor: p.surface, borderWidth: 2 },
        emphasis: { scale: true, scaleSize: 4 },
        data: merged.value.map((item) => ({ name: item.name, value: item.value })),
      },
    ],
    aria: { enabled: true },
  }
})

const summary = computed(() => {
  if (total.value <= 0) return '暂无占比数据'
  const text = merged.value
    .filter((item) => item.value > 0)
    .slice(0, 5)
    .map((item) => `${item.name} ${formatNumber(item.value)}（${formatPercent(total.value > 0 ? item.value / total.value : null)}）`)
    .join('；')
  return `合计 ${formatNumber(total.value)} ${props.unit}；${text}。`
})
</script>

<template>
  <EChartCanvas :option="option" :summary="summary" :height="height" />
</template>
