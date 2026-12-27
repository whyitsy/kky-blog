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
  if (!traffic.value || !hasData.value) return { value: '—', note: '埋点上线后开始积累' }
  if (total === 0) return { value: '—', note: '区间内暂无页面浏览' }
  if (!sampleSufficient(total)) {
    return { value: '—', note: `样本不足（${formatNumber(total)} 次 page_view）` }
  }
  return { value: formatPercent(bots?.botRatio ?? null), note: `机器人 ${formatNumber(bots?.botPageViews ?? 0)} / 人类 ${formatNumber(bots?.humanPageViews ?? 0)}` }
})

const kpiCards = computed(() => {
  const make = (key: string, label: string, hint: string, tone: 'default' | 'brand' = 'default') => {
    if (!traffic.value) return { key, label, hint, tone, value: '—', note: '' }
    if (!hasData.value) return { key, label, hint, tone, value: '—', note: '埋点上线后开始积累' }
    return {
      key,
      label,
      hint,
      tone,
      value: formatNumber(sourcePv.value.get(key) ?? 0),
      note: '',
    }
  }
  return [
    make('search', '搜索引擎 PV', '来源分类为 search 的非机器人 page_view；具体搜索引擎见下方明细。', 'brand'),
    make('direct', '直接访问 PV', '无 referrer 或无法归类来源的非机器人 page_view（不隐藏「直接访问」）。'),
    make('social', '社交平台 PV', '来源分类为 social 的非机器人 page_view。'),
    make('referral', '外部链接 PV', '来源分类为 referral 的非机器人 page_view；外链域名 Top 见下方。'),
    make('internal', '站内跳转 PV', '来源分类为 internal 的非机器人 page_view。'),
    make('campaign', '活动（UTM）PV', '带有效 utm_* 参数的 page_view（优先归为 campaign）。'),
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
  { key: 'pv', label: 'page_view', align: 'right' as const },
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
        :extra="traffic.hasData ? '' : '区间内暂无事件数据（埋点上线后开始积累）'"
      />

      <div class="kpi-grid">
        <KpiCard
          v-for="card in kpiCards"
          :key="card.key"
          :label="card.label"
          :value="card.value"
          :hint="card.hint"
          :tone="card.tone"
          :note="card.note"
        />
        <KpiCard
          label="机器人访问占比（page_view）"
          :value="botCard.value"
          :note="botCard.note"
          hint="机器人按 UA 与客户端特征由服务端判定；机器人事件保留但不进入 PV/UV/会话/有效阅读等用户指标。占比按 page_view 计算。"
          tone="warning"
        />
      </div>

      <div class="analytics-grid two-cols">
        <ChartPanel
          title="来源构成"
          hint="来源按 referrer / UTM 归类为直接/站内/搜索引擎/社交/外链/活动；只统计非机器人 page_view；Top 5 + 其他。"
          :loading="loading"
          :error="error"
          :empty="!traffic.sources.length"
          empty-title="暂无来源数据"
          empty-text="埋点上线后开始积累；不把缺失来源伪造成「直接访问」。"
          :has-data="Boolean(traffic)"
          @retry="reload"
        >
          <ShareChart :items="sourceItems" unit="次浏览" />
          <template #table>
            <DataTable :columns="sourceColumns" :rows="sourceRows" />
          </template>
        </ChartPanel>

        <ChartPanel
          title="人机访问占比（page_view）"
          hint="机器人事件保留但不进入用户指标；占比按 page_view 计算；样本 <30 时 KPI 卡不显示百分比，表格仍给出绝对数。"
          :loading="loading"
          :error="error"
          :empty="botsTotal === 0"
          empty-title="暂无页面浏览"
          empty-text="区间内没有可统计的 page_view 事件。"
          :has-data="Boolean(traffic)"
          @retry="reload"
        >
          <ShareChart :items="botItems" unit="次 page_view" :max-slices="2" />
          <template #table>
            <DataTable :columns="botColumns" :rows="botRows" />
          </template>
        </ChartPanel>
      </div>

      <ChartPanel
        title="PV / UV 趋势（同区间总览聚合）"
        :hint="`按${granularityLabel}汇总；PV=非机器人 page_view，UV=区间内去重访客；图表只画 PV/UV 两条线，会话见表格，避免双 Y 轴。`"
        :loading="overviewLoading"
        :error="overviewError"
        :empty="trendEmpty"
        empty-title="暂无趋势数据"
        empty-text="埋点上线后开始积累；不绘制伪造的 0 线。"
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
          hint="来源分类为 search 的 page_view，按 SourceDetail 平台名聚合（如 google/bing/baidu）；非机器人。"
          :loading="loading"
          :error="error"
          :empty="!searchEngineItems.length"
          empty-title="暂无搜索引擎来源"
          empty-text="没有已归类的搜索引擎访问；不伪造平台名称。"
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
          hint="来源分类为 social 的 page_view，按平台名聚合；非机器人。"
          :loading="loading"
          :error="error"
          :empty="!socialItems.length"
          empty-title="暂无社交来源"
          empty-text="没有已归类的社交平台访问。"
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
          hint="来源分类为 referral 的 page_view，按 referrer host 聚合；非机器人。"
          :loading="loading"
          :error="error"
          :empty="!referrerItems.length"
          empty-title="暂无外链来源"
          empty-text="没有已归类的站外链接访问。"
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
            <p class="panel-hint">
              utm_source / utm_medium / utm_campaign 由服务端从进入页的 utm_* 参数归类；带任一有效 UTM 的访问优先归为活动。
            </p>
          </div>
        </div>
        <DataTable
          :columns="campaignColumns"
          :rows="campaignRows"
          :empty-text="traffic.hasData ? '所选区间没有 UTM 活动流量' : '埋点上线后开始积累'"
        />
      </section>

      <p class="analytics-note">
        说明：来源归类与机器人判定全部由服务端完成；本页只展示非机器人用户指标，机器人仅在「人机访问占比」中单独体现。
      </p>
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
.panel-hint {
  margin: var(--space-1) 0 0;
  font: var(--text-caption);
  color: var(--text-subtle);
  line-height: 1.7;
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
.analytics-note {
  margin: 0;
  font: var(--text-caption);
  color: var(--text-subtle);
  line-height: 1.7;
}
</style>
