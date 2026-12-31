<script setup lang="ts">
import { computed } from 'vue'
import { getAnalyticsOverview, getAnalyticsTraffic } from '@/api/analytics'
import { useAnalyticsContext } from '@/composables/analyticsContext'
import { useAnalyticsQuery } from '@/composables/useAnalyticsQuery'
import KpiCard from '@/components/admin/analytics/KpiCard.vue'
import ChartPanel from '@/components/admin/analytics/ChartPanel.vue'
import DataTable from '@/components/admin/analytics/DataTable.vue'
import AnalyticsMetaLine from '@/components/admin/analytics/AnalyticsMetaLine.vue'
import LineTrendChart from '@/components/admin/charts/LineTrendChart.vue'
import RankBarChart from '@/components/admin/charts/RankBarChart.vue'
import ShareChart from '@/components/admin/charts/ShareChart.vue'
import {
  formatNumber,
  formatPercent,
  sampleSufficient,
  sourceTypeLabel,
} from '@/utils/analyticsFormat'

const ctx = useAnalyticsContext()
const deps = [
  () => ctx.range.value.from,
  () => ctx.range.value.to,
  () => ctx.refreshKey.value,
]

const {
  data: traffic,
  loading,
  error,
  lastUpdated,
  reload,
} = useAnalyticsQuery(
  (signal) =>
    getAnalyticsTraffic({ from: ctx.range.value.from, to: ctx.range.value.to, signal }),
  deps,
)

const {
  data: overview,
  loading: overviewLoading,
  error: overviewError,
  reload: reloadOverview,
} = useAnalyticsQuery(
  (signal) =>
    getAnalyticsOverview({ from: ctx.range.value.from, to: ctx.range.value.to, signal }),
  deps,
)

const hasData = computed(() => traffic.value?.hasData === true)

const sourcePv = computed(() => {
  const map = new Map<string, number>()
  for (const s of traffic.value?.sources ?? []) map.set(s.sourceType, s.pv)
  return map
})

const botCard = computed(() => {
  const bots = traffic.value?.bots
  const total = (bots?.botPageViews ?? 0) + (bots?.humanPageViews ?? 0)
  if (!traffic.value || !hasData.value) return { value: '—', note: '暂无数据' }
  if (total === 0) return { value: '—', note: '区间内暂无页面浏览' }
  if (!sampleSufficient(total)) {
    return { value: '—', note: `样本不足（${formatNumber(total)} 次页面浏览）` }
  }
  return { value: formatPercent(bots?.botRatio ?? null), note: `机器人 ${formatNumber(bots?.botPageViews ?? 0)} / 人类 ${formatNumber(bots?.humanPageViews ?? 0)}` }
})

const kpiCards = computed(() => {
  const make = (key: string, label: string, tone: 'default' | 'brand' = 'default') => {
    if (!traffic.value) return { key, label, tone, value: '—', note: '' }
    if (!hasData.value) return { key, label, tone, value: '—', note: '暂无数据' }
    return {
      key,
      label,
      tone,
      value: formatNumber(sourcePv.value.get(key) ?? 0),
      note: '',
    }
  }
  return [
    make('search', '搜索引擎 PV', 'brand'),
    make('direct', '直接访问 PV'),
    make('social', '社交平台 PV'),
    make('referral', '外部链接 PV'),
    make('internal', '站内跳转 PV'),
    make('campaign', '活动（UTM）PV'),
  ]
})

function breakdownItems(list: { key: string | null; pv: number }[] | undefined) {
  return (list ?? []).map((item) => ({ name: item.key || '未知', value: item.pv }))
}

const searchEngineItems = computed(() => breakdownItems(traffic.value?.topSearchEngines))
const socialItems = computed(() => breakdownItems(traffic.value?.topSocial))
const referrerItems = computed(() => breakdownItems(traffic.value?.topReferrers))

function breakdownRows(list: { key: string | null; pv: number; uv: number }[] | undefined) {
  return (list ?? []).map((item) => ({
    key: item.key || '未知',
    pv: item.pv,
    uv: item.uv,
  })) as Record<string, unknown>[]
}
const breakdownColumns = [
  { key: 'key', label: '来源' },
  { key: 'pv', label: 'PV', align: 'right' as const },
  { key: 'uv', label: 'UV', align: 'right' as const },
]
const searchEngineRows = computed(() => breakdownRows(traffic.value?.topSearchEngines))
const socialRows = computed(() => breakdownRows(traffic.value?.topSocial))
const referrerRows = computed(() => breakdownRows(traffic.value?.topReferrers))

const sourceItems = computed(() =>
  (traffic.value?.sources ?? []).map((s) => ({ name: sourceTypeLabel(s.sourceType), value: s.pv })),
)
const sourceRows = computed(
  () =>
    (traffic.value?.sources ?? []).map((s) => ({
      source: sourceTypeLabel(s.sourceType),
      pv: s.pv,
      uv: s.uv,
    })) as Record<string, unknown>[],
)
const sourceColumns = [
  { key: 'source', label: '来源' },
  { key: 'pv', label: 'PV', align: 'right' as const },
  { key: 'uv', label: 'UV', align: 'right' as const },
]

const campaignRows = computed(
  () =>
    (traffic.value?.campaigns ?? []).map((c) => ({
      source: c.utmSource || '—',
      medium: c.utmMedium || '—',
      campaign: c.utmCampaign || '—',
      pv: c.pv,
      uv: c.uv,
    })) as Record<string, unknown>[],
)
const campaignColumns = [
  { key: 'source', label: 'utm_source' },
  { key: 'medium', label: 'utm_medium' },
  { key: 'campaign', label: 'utm_campaign' },
  { key: 'pv', label: 'PV', align: 'right' as const },
  { key: 'uv', label: 'UV', align: 'right' as const },
]

const botItems = computed(() => {
  const bots = traffic.value?.bots
  const human = bots?.humanPageViews ?? 0
  const bot = bots?.botPageViews ?? 0
  return [
    { name: '人类访问', value: human },
    { name: '机器人访问', value: bot },
  ]
})
const botRows = computed(() => {
  const bots = traffic.value?.bots
  const human = bots?.humanPageViews ?? 0
  const bot = bots?.botPageViews ?? 0
  const total = human + bot
  return [
    { kind: '人类访问', pv: human, ratio: formatPercent(total > 0 ? human / total : null) },
    { kind: '机器人访问', pv: bot, ratio: formatPercent(total > 0 ? bot / total : null) },
  ] as Record<string, unknown>[]
})
const botColumns = [
  { key: 'kind', label: '类型' },
  { key: 'pv', label: '页面浏览', align: 'right' as const },
  { key: 'ratio', label: '占比', align: 'right' as const },
]
const botsTotal = computed(
  () => (traffic.value?.bots?.humanPageViews ?? 0) + (traffic.value?.bots?.botPageViews ?? 0),
)

/* ---- 趋势（复用 overview 同区间聚合） ---- */
const trendLabels = computed(() => (overview.value?.trend ?? []).map((p) => p.date))
const trendSeries = computed(() => [
  { key: 'pv', name: 'PV', values: (overview.value?.trend ?? []).map((p) => p.pv) },
  { key: 'uv', name: 'UV', values: (overview.value?.trend ?? []).map((p) => p.uv) },
])
const trendEmpty = computed(
  () => !overview.value || !overview.value.hasData || overview.value.trend.length === 0,
)
const trendRows = computed(
  () =>
    (overview.value?.trend ?? []).map((p) => ({
      date: p.date,
      pv: p.pv,
      uv: p.uv,
      sessions: p.sessions,
    })) as Record<string, unknown>[],
)
const trendColumns = [
  { key: 'date', label: '日期/周' },
  { key: 'pv', label: 'PV', align: 'right' as const },
  { key: 'uv', label: 'UV', align: 'right' as const },
  { key: 'sessions', label: '会话', align: 'right' as const },
]
const granularityLabel = computed(() =>
  overview.value?.trendGranularity === 'week' ? '按周（周一起）' : '按日',
)
</script>

<template>
  <div class="analytics-tab">
    <div v-if="error && !traffic" class="banner banner-error" role="alert">
      <span>{{ error }}</span>
      <button type="button" class="btn btn-ghost btn-sm" @click="reload">重试</button>
    </div>

    <div v-else-if="loading && !traffic" class="skeleton-wrap" aria-hidden="true">
      <div class="skeleton-kpi-row">
        <span v-for="n in 6" :key="n" class="skeleton-kpi shimmer" />
      </div>
      <span class="skeleton-block shimmer" />
    </div>

    <template v-else-if="traffic">
      <div v-if="error" class="banner banner-error" role="alert">
        <span>{{ error }}</span>
        <button type="button" class="btn btn-ghost btn-sm" @click="reload">重试</button>
      </div>

      <AnalyticsMetaLine
        :timezone="traffic.timezone"
        :data-since="traffic.dataSince"
        :updated-at="lastUpdated"
      />

      <div class="kpi-grid">
        <KpiCard
          v-for="card in kpiCards"
          :key="card.key"
          :label="card.label"
          :value="card.value"
          :tone="card.tone"
          :note="card.note"
        />
        <KpiCard
          label="机器人访问占比"
          :value="botCard.value"
          :note="botCard.note"
          tone="warning"
        />
      </div>

      <div class="analytics-grid two-cols">
        <ChartPanel
          title="来源构成"
          :loading="loading"
          :error="error"
          :empty="!traffic.sources.length"
          empty-title="暂无来源数据"
          empty-text="暂无数据"
          :has-data="Boolean(traffic)"
          @retry="reload"
        >
          <ShareChart :items="sourceItems" unit="次浏览" />
          <template #table>
            <DataTable :columns="sourceColumns" :rows="sourceRows" />
          </template>
        </ChartPanel>

        <ChartPanel
          title="人机访问占比"
          :loading="loading"
          :error="error"
          :empty="botsTotal === 0"
          empty-title="暂无页面浏览"
          empty-text="所选区间暂无数据"
          :has-data="Boolean(traffic)"
          @retry="reload"
        >
          <ShareChart :items="botItems" unit="次页面浏览" :max-slices="2" />
          <template #table>
            <DataTable :columns="botColumns" :rows="botRows" />
          </template>
        </ChartPanel>
      </div>

      <ChartPanel
        title="PV / UV 趋势"
        :loading="overviewLoading"
        :error="overviewError"
        :empty="trendEmpty"
        empty-title="暂无趋势数据"
        empty-text="暂无数据"
        :has-data="Boolean(overview)"
        @retry="reloadOverview"
      >
        <template #actions>
          <span class="chart-note">{{ granularityLabel }}</span>
        </template>
        <LineTrendChart :labels="trendLabels" :series="trendSeries" unit="次" />
        <template #table>
          <DataTable :columns="trendColumns" :rows="trendRows" max-height="320px" />
        </template>
      </ChartPanel>

      <div class="analytics-grid three-cols">
        <ChartPanel
          title="搜索引擎 Top"
          :loading="loading"
          :error="error"
          :empty="!searchEngineItems.length"
          empty-title="暂无搜索引擎来源"
          empty-text="暂无数据"
          :has-data="Boolean(traffic)"
          @retry="reload"
        >
          <RankBarChart :items="searchEngineItems" unit="次浏览" />
          <template #table>
            <DataTable :columns="breakdownColumns" :rows="searchEngineRows" />
          </template>
        </ChartPanel>

        <ChartPanel
          title="社交平台 Top"
          :loading="loading"
          :error="error"
          :empty="!socialItems.length"
          empty-title="暂无社交来源"
          empty-text="暂无数据"
          :has-data="Boolean(traffic)"
          @retry="reload"
        >
          <RankBarChart :items="socialItems" unit="次浏览" />
          <template #table>
            <DataTable :columns="breakdownColumns" :rows="socialRows" />
          </template>
        </ChartPanel>

        <ChartPanel
          title="外链域名 Top"
          :loading="loading"
          :error="error"
          :empty="!referrerItems.length"
          empty-title="暂无外链来源"
          empty-text="暂无数据"
          :has-data="Boolean(traffic)"
          @retry="reload"
        >
          <RankBarChart :items="referrerItems" unit="次浏览" />
          <template #table>
            <DataTable :columns="breakdownColumns" :rows="referrerRows" />
          </template>
        </ChartPanel>
      </div>

      <section class="panel" aria-labelledby="utm-title">
        <div class="panel-head">
          <div>
            <h2 id="utm-title" class="panel-title">UTM 活动</h2>
          </div>
        </div>
        <DataTable
          :columns="campaignColumns"
          :rows="campaignRows"
          empty-text="所选区间暂无数据"
        />
      </section>
    </template>
  </div>
</template>

<style scoped>
.analytics-tab {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  min-width: 0;
}
.kpi-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 180px), 1fr));
  gap: var(--space-3);
}
/* 宽屏限制列数：KPI 2–6 列（窄屏由 auto-fit 决定），避免在 1920/2560/3840 被拉成一排超宽小卡 */
@media (min-width: 1280px) {
  .kpi-grid {
    grid-template-columns: repeat(4, minmax(0, 1fr));
  }
}
@media (min-width: 1700px) {
  .kpi-grid {
    grid-template-columns: repeat(5, minmax(0, 1fr));
  }
}
@media (min-width: 2300px) {
  .kpi-grid {
    grid-template-columns: repeat(6, minmax(0, 1fr));
  }
}
.analytics-grid {
  display: grid;
  gap: var(--space-4);
  min-width: 0;
}
/* 宽屏图表 2–3 列封顶：两列网格恒为 2 列（窄屏 1 列），三列网格在宽屏最多 3 列 */
.analytics-grid.two-cols {
  grid-template-columns: repeat(2, minmax(0, 1fr));
}
.analytics-grid.three-cols {
  grid-template-columns: repeat(3, minmax(0, 1fr));
}
@media (max-width: 1279px) {
  .analytics-grid.three-cols {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
@media (max-width: 1023px) {
  .analytics-grid.two-cols {
    grid-template-columns: minmax(0, 1fr);
  }
}
@media (max-width: 767px) {
  .analytics-grid.three-cols {
    grid-template-columns: minmax(0, 1fr);
  }
}
.panel {
  transition: none;
  min-width: 0;
}
.panel-head {
  margin-bottom: var(--space-3);
}
.panel-title {
  margin: 0;
  font: var(--text-body);
  font-weight: 700;
  color: var(--text-strong);
}
.chart-note {
  font: var(--text-caption);
  color: var(--text-subtle);
  white-space: nowrap;
}
.banner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-3);
  flex-wrap: wrap;
}
.skeleton-wrap {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.skeleton-kpi-row {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(160px, 1fr));
  gap: var(--space-3);
}
.skeleton-kpi {
  height: 92px;
  border-radius: var(--radius-lg);
  background: var(--bg-raised);
}
.skeleton-block {
  height: 260px;
  border-radius: var(--radius-lg);
  background: var(--bg-raised);
}
</style>
