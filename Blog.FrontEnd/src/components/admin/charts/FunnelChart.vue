<script setup lang="ts">
import { computed } from 'vue'
import type { EChartsCoreOption } from 'echarts/core'
import EChartCanvas from './EChartCanvas.vue'
import { useChartTheme } from './useChartTheme'
import { chartMotion, useReducedMotion } from './chartMotion'
import { formatNumber, formatPercent } from '@/utils/analyticsFormat'

interface FunnelStage {
  name: string
  value: number
}

const props = withDefaults(
  defineProps<{
    stages: FunnelStage[]
    height?: number
  }>(),
  { height: 280 },
)

const palette = useChartTheme()
const reducedMotion = useReducedMotion()

const option = computed<EChartsCoreOption>(() => {
  const p = palette.value
  const opens = props.stages[0]?.value ?? 0
  return {
    ...chartMotion(reducedMotion.value, 'funnel'),
    color: [p.brand, p.success, p.info],
    tooltip: {
      trigger: 'item',
      confine: true,
      backgroundColor: p.raised,
      borderColor: p.border,
      textStyle: { color: p.text, fontSize: 12 },
      formatter: (params: unknown) => {
        const q = params as { name?: string; value?: number }
        const value = q.value ?? 0
        const ratio = opens > 0 ? value / opens : null
        return `${q.name ?? ''}<br/>${formatNumber(value)} 次（占打开 ${formatPercent(ratio)}）`
      },
    },
    series: [
      {
        id: 'funnel',
        type: 'funnel',
        animationType: 'expansion',
        left: '8%',
        right: '8%',
        top: 12,
        bottom: 12,
        minSize: '28%',
        maxSize: '96%',
        sort: 'none',
        gap: 2,
        funnelAlign: 'center',
        label: {
          show: true,
          position: 'inside',
          color: p.surface,
          fontSize: 12,
          fontWeight: 600,
          formatter: (params: unknown) => {
            const q = params as { name?: string; value?: number }
            return `${q.name ?? ''}：${formatNumber(q.value ?? 0)}`
          },
        },
        labelLine: { show: false },
        itemStyle: { borderColor: p.surface, borderWidth: 2 },
        emphasis: { label: { fontSize: 13 } },
        data: props.stages.map((stage) => ({ name: stage.name, value: stage.value })),
      },
    ],
    aria: { enabled: true },
  }
})

const summary = computed(() => {
  const opens = props.stages[0]?.value ?? 0
  if (opens <= 0) return '暂无文章打开记录'
  const text = props.stages
    .map((stage) => `${stage.name} ${formatNumber(stage.value)}（${formatPercent(opens > 0 ? stage.value / opens : null)}）`)
    .join(' → ')
  return `阅读漏斗（嵌套口径）：${text}。有效阅读 = 离页停留 ≥10 秒或滚动 ≥25%；读完 = 滚动 ≥90%。`
})
</script>

<template>
  <EChartCanvas :option="option" :summary="summary" :height="height" />
</template>
