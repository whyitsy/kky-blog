<script setup lang="ts">
import { computed, ref } from 'vue'
import { RouterLink } from 'vue-router'
import {
  getAnalyticsContent,
  getAnalyticsOverview,
  getAnalyticsVisits,
} from '@/api/analytics'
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
  deltaDirection,
  displayRate,
  formatDateTimeInZone,
  formatDeltaPercent,
  formatNumber,
  maskIp,
  sampleSufficient,
  sourceTypeLabel,
  truncatePath,
  type DeltaDirection,
} from '@/utils/analyticsFormat'
import type { AnalyticsMetricDto } from '@/types'

const ctx = useAnalyticsContext()
const deps = [
  () => ctx.range.value.from,
  () => ctx.range.value.to,
  () => ctx.refreshKey.value,
]

const {
  data: overview,
  loading: overviewLoading,
  error: overviewError,
  lastUpdated: overviewUpdated,
  reload: reloadOverview,
} = useAnalyticsQuery(
  (signal) =>
    getAnalyticsOverview({ from: ctx.range.value.from, to: ctx.range.value.to, signal }),
  deps,
)

const {
  data: content,
  loading: contentLoading,
  error: contentError,
  reload: reloadContent,
} = useAnalyticsQuery(
  (signal) =>
    getAnalyticsContent({ from: ctx.range.value.from, to: ctx.range.value.to, signal }),
  deps,
)

const {
  data: visits,
  loading: visitsLoading,
  error: visitsError,
  reload: reloadVisits,
} = useAnalyticsQuery(
  (signal) =>
    getAnalyticsVisits({
      from: ctx.range.value.from,
      to: ctx.range.value.to,
      page: 1,
      pageSize: 10,
      signal,
    }),
  deps,
)

const hasData = computed(() => overview.value?.hasData === true)
const comparisonAvailable = computed(() => overview.value?.comparisonAvailable === true)
const metricMap = computed(() => {
  const map = new Map<string, AnalyticsMetricDto>()
  for (const m of overview.value?.metrics ?? []) map.set(m.key, m)
  return map
})

const postOpensValue = computed(() => metricMap.value.get('postOpens')?.value ?? 0)

interface KpiCardView {
  key: string
  label: string
  value: string
  hint: string
  deltaText?: string
  deltaDirection?: DeltaDirection
  previousText?: string
  note?: string
  tone?: 'default' | 'brand' | 'success' | 'warning' | 'danger'
  insufficient?: boolean
  loading?: boolean
}

function metricCard(
  key: string,
  label: string,
  hint: string,
  tone: KpiCardView['tone'] = 'default',
): KpiCardView {
  const card: KpiCardView = { key, label, hint, value: '—', tone, loading: overviewLoading.value }
  if (!overview.value) return card
  if (!hasData.value) {
    card.note = '埋点上线后开始积累'
    return card
  }
  const m = metricMap.value.get(key)
  if (!m) return card
  card.value = formatNumber(m.value)
  if (!ctx.compareEnabled.value) return card
  if (!comparisonAvailable.value) {
    card.previousText = '上期数据不足'
    return card
  }
  if (m.previous === null) {
    card.previousText = '上期无数据'
    return card
  }
  if (m.previous === 0) {
    card.previousText = '上期为 0，不计环比'
    return card
  }
  card.deltaText = formatDeltaPercent(m.deltaPercent)
  card.deltaDirection = deltaDirection(m.deltaPercent)
  card.previousText = `上期 ${formatNumber(m.previous)}`
  return card
}

function rateCard(
  key: 'validReadRate' | 'readCompleteRate',
  label: string,
  hint: string,
): KpiCardView {
  const card: KpiCardView = { key, label, hint, value: '—', tone: 'success', loading: overviewLoading.value }
  if (!overview.value) return card
  if (!hasData.value) {
    card.note = '埋点上线后开始积累'
    return card
  }
  const opens = postOpensValue.value
  if (opens <= 0) {
    card.note = '暂无文章打开记录'
    return card
  }
  if (!sampleSufficient(opens)) {
    card.insufficient = true
    card.value = '—'
    return card
  }
  const rate = overview.value.rates[key]
  card.value = displayRate(rate, opens) ?? '—'
  card.note = `样本 ${formatNumber(opens)} 次文章打开`
  return card
}

const kpiCards = computed<KpiCardView[]>(() => {
  const cards: KpiCardView[] = [
    metricCard('pv', 'PV（页面浏览）', '非机器人 page_view 事件数；已排除 /admin 等私密路径；同标签 30 秒内重复浏览由前端去重。', 'brand'),
    metricCard('uv', 'UV（访客）', '区间内非机器人事件去重 VisitorId 数；不把每日 UV 相加当作区间 UV。'),
    metricCard('sessions', '会话', '同一访客两次事件间隔超过 30 分钟即新会话（服务端查询时计算，不落库）。'),
    metricCard('postOpens', '文章打开', 'target_type=post 的 page_view 次数，不等同于有效阅读。'),
    metricCard('validReads', '有效阅读', '有同 ViewId 的离页事件，且停留 ≥10 秒或滚动 ≥25%（按文章计）；读完是它的子集。', 'success'),
    rateCard('readCompleteRate', '读完率', '读完次数 ÷ 文章打开次数；滚动 ≥90% 即读完（嵌套口径，读完 ⊆ 有效阅读 ⊆ 打开）。'),
    rateCard('validReadRate', '有效阅读率', '有效阅读次数 ÷ 文章打开次数；样本不足 30 次时不显示比率。'),
    metricCard('searchCount', '搜索次数', 'search_submit 事件数（按 searchId 计）；零结果与点击率见「搜索」页签。'),
  ]
  return cards
})

const overviewMetaExtra = computed(() => {
  const o = overview.value
  if (!o) return ''
  if (!o.hasData) return '区间内暂无事件数据（埋点上线后开始积累）'
  if (!o.comparisonAvailable) return '历史数据不足一个完整周期，暂不显示环比'
  if (o.previousRange) return `对比区间 ${o.previousRange.from} ~ ${o.previousRange.to}`
  return ''
})

/* ---- 趋势 ---- */
const trendLabels = computed(() => (overview.value?.trend ?? []).map((p) => p.date))
const trendSeries = computed(() => [
  { key: 'pv', name: 'PV', values: (overview.value?.trend ?? []).map((p) => p.pv) },
  { key: 'uv', name: 'UV', values: (overview.value?.trend ?? []).map((p) => p.uv) },
])
const granularityLabel = computed(() =>
  overview.value?.trendGranularity === 'week' ? '按周（周一起）' : '按日',
)
const trendEmpty = computed(
  () => !overview.value || !overview.value.hasData || overview.value.trend.length === 0,
)
const trendEmptyText = computed(() => {
  if (!overview.value) return ''
  if (!overview.value.hasData) return '埋点上线后开始积累，暂无趋势数据；不显示伪造的 0 线。'
  return '当前区间没有页面浏览事件。'
})
const trendRows = computed(
  () =>
    (overview.value?.trend ?? []).map((p) => ({
      date: p.date,
      pv: p.pv,
      uv: p.uv,
      sessions: p.sessions,
      postOpens: p.postOpens,
      validReads: p.validReads,
      readsCompleted: p.readsCompleted,
    })) as Record<string, unknown>[],
)
const trendColumns = [
  { key: 'date', label: '日期' },
  { key: 'pv', label: 'PV', align: 'right' as const },
  { key: 'uv', label: 'UV', align: 'right' as const },
  { key: 'sessions', label: '会话', align: 'right' as const },
  { key: 'postOpens', label: '文章打开', align: 'right' as const },
  { key: 'validReads', label: '有效阅读', align: 'right' as const },
  { key: 'readsCompleted', label: '读完', align: 'right' as const },
]

/* ---- Top 文章 ---- */
type TopMetric = 'validReads' | 'opens'
const topMetricPicked = ref<TopMetric | null>(null)
const autoTopMetric = computed<TopMetric>(() => {
  const posts = overview.value?.topPosts ?? []
  const valid = posts.reduce((sum, p) => sum + p.validReads, 0)
  const opens = posts.reduce((sum, p) => sum + p.opens, 0)
  return valid > 0 || opens === 0 ? 'validReads' : 'opens'
})
const topMetric = computed<TopMetric>(() => topMetricPicked.value ?? autoTopMetric.value)
const topItems = computed(() =>
  (overview.value?.topPosts ?? []).map((p) => ({
    name: p.title,
    value: topMetric.value === 'validReads' ? p.validReads : p.opens,
  })),
)
const topEmpty = computed(
  () => !overview.value || !overview.value.hasData || overview.value.topPosts.length === 0,
)
const topTableRows = computed(
  () =>
    (overview.value?.topPosts ?? []).map((p) => ({
      title: p.title,
      postId: p.postId,
      slug: p.slug,
      opens: p.opens,
      validReads: p.validReads,
      readsCompleted: p.readsCompleted,
    })) as Record<string, unknown>[],
)
const topColumns = [
  { key: 'title', label: '文章' },
  { key: 'opens', label: '打开', align: 'right' as const },
  { key: 'validReads', label: '有效阅读', align: 'right' as const },
  { key: 'readsCompleted', label: '读完', align: 'right' as const },
]

/* ---- 来源结构 ---- */
const sourceItems = computed(() =>
  (overview.value?.sources ?? []).map((s) => ({
    name: sourceTypeLabel(s.sourceType),
    value: s.pv,
  })),
)
const sourceEmpty = computed(
  () => !overview.value || !overview.value.hasData || overview.value.sources.length === 0,
)
const sourceRows = computed(
  () =>
    (overview.value?.sources ?? []).map((s) => ({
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

/* ---- 最近访问 ---- */
const recentVisitRows = computed(
  () =>
    (visits.value?.items ?? []).map((item) => ({
      occurredAt: formatDateTimeInZone(item.occurredAt, visits.value?.timezone ?? 'Asia/Shanghai'),
      path: truncatePath(item.path, 36),
      fullPath: item.path ?? '',
      source: sourceTypeLabel(item.sourceType),
      device: item.deviceType,
      ip: maskIp(item.ipAddress),
      isBot: item.isBot,
    })) as Record<string, unknown>[],
)
const recentVisitColumns = [
  { key: 'occurredAt', label: '时间' },
  { key: 'path', label: '路径' },
  { key: 'source', label: '来源' },
  { key: 'device', label: '设备' },
  { key: 'ip', label: 'IP（脱敏）' },
]
const recentVisitsEmpty = computed(
  () => !visits.value || !visits.value.hasData || visits.value.items.length === 0,
)
const recentVisitsEmptyText = computed(() => {
  if (!visits.value) return ''
  if (!visits.value.hasData) return '区间内暂无访问事件。'
  return '当前区间没有访问明细。'
})

/* ---- 内容快照（独立于事件数据） ---- */
const snapshotItems = computed(() => {
  const s = content.value?.stock
  if (!s) return []
  return [
    { label: '已发布文章', value: formatNumber(s.publishedCount), hint: 'Posts.PublishedAt 非空' },
    { label: '草稿', value: formatNumber(s.draftCount), hint: '尚未发布' },
    { label: '总字数（已发布）', value: formatNumber(s.totalWordCount), hint: '按正文字符数汇总' },
    { label: '均字数（已发布）', value: formatNumber(s.averageWordCount), hint: '总字数 ÷ 已发布篇数' },
    { label: '建站天数', value: formatNumber(s.siteDays), hint: '来自站点建站日期配置' },
    { label: '历史累计浏览（旧口径）', value: formatNumber(s.historicalViewTotal), hint: 'Posts.ViewCount 汇总，仅已发布文章；与新埋点 PV/阅读口径独立' },
  ]
})
</script>

<template>
  <div class="analytics-tab">
    <div v-if="overviewError && !overview" class="banner banner-error" role="alert">
      <span>{{ overviewError }}</span>
      <button type="button" class="btn btn-ghost btn-sm" @click="reloadOverview">重试</button>
    </div>
    <template v-else>
      <div v-if="overviewError" class="banner banner-error" role="alert">
        <span>{{ overviewError }}</span>
        <button type="button" class="btn btn-ghost btn-sm" @click="reloadOverview">重试</button>
      </div>

      <AnalyticsMetaLine
        :timezone="overview?.timezone"
        :data-since="overview?.dataSince"
        :updated-at="overviewUpdated"
        :extra="overviewMetaExtra"
      />

      <div class="kpi-grid">
        <KpiCard
          v-for="card in kpiCards"
          :key="card.key"
          :label="card.label"
          :value="card.value"
          :hint="card.hint"
          :delta-text="card.deltaText"
          :delta-direction="card.deltaDirection"
          :previous-text="card.previousText"
          :note="card.note"
          :tone="card.tone"
          :loading="card.loading"
          :insufficient="card.insufficient"
        />
      </div>

      <section class="panel snapshot-panel" aria-labelledby="overview-snapshot-title">
        <div class="panel-head">
          <div>
            <h2 id="overview-snapshot-title" class="panel-title">内容快照</h2>
            <p class="panel-hint">来自现有内容数据，独立于埋点；埋点尚未有数据时也会显示。</p>
          </div>
          <RouterLink class="btn btn-ghost btn-sm" to="/admin/analytics/content">查看内容页签</RouterLink>
        </div>
        <p v-if="contentError" class="banner banner-error" role="alert">
          <span>{{ contentError }}</span>
          <button type="button" class="btn btn-ghost btn-sm" @click="reloadContent">重试</button>
        </p>
        <div v-if="contentLoading && !content" class="snapshot-grid" aria-hidden="true">
          <div v-for="n in 6" :key="n" class="snapshot-item snapshot-skeleton shimmer" />
        </div>
        <div v-else-if="snapshotItems.length" class="snapshot-grid">
          <div v-for="item in snapshotItems" :key="item.label" class="snapshot-item" :title="item.hint">
            <span class="snapshot-label">{{ item.label }}</span>
            <span class="snapshot-value">{{ item.value }}</span>
          </div>
        </div>
        <p v-else-if="!contentError" class="muted">暂无内容数据</p>
      </section>

      <ChartPanel
        title="PV / UV 趋势"
        :hint="`按${granularityLabel}汇总；PV=非机器人 page_view，UV=区间内去重访客；日期按站点时区（${overview?.timezone ?? '—'}）分桶。`"
        :loading="overviewLoading"
        :error="overviewError"
        :empty="trendEmpty"
        :empty-title="overview?.hasData ? '暂无趋势数据' : '数据积累中'"
        :empty-text="trendEmptyText"
        :has-data="Boolean(overview)"
        :default-view="overview?.trend && overview.trend.length > 0 ? 'chart' : 'table'"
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

      <div class="analytics-grid two-cols">
        <ChartPanel
          title="Top 文章"
          hint="按埋点阅读口径：有效阅读优先、打开次数次之排序（不是旧 ViewCount）；未形成有效阅读的文章有效阅读为 0。"
          :loading="overviewLoading"
          :error="overviewError"
          :empty="topEmpty"
          :empty-title="overview?.hasData ? '暂无文章打开' : '数据积累中'"
          empty-text="埋点上线后开始积累；文章打开与有效阅读来自 page_view / page_leave 事件。"
          :has-data="Boolean(overview)"
          @retry="reloadOverview"
        >
          <template #actions>
            <div class="metric-toggle" role="group" aria-label="Top 文章排序指标">
              <button
                type="button"
                class="metric-btn"
                :class="{ active: topMetric === 'validReads' }"
                :aria-pressed="topMetric === 'validReads'"
                @click="topMetricPicked = 'validReads'"
              >
                有效阅读
              </button>
              <button
                type="button"
                class="metric-btn"
                :class="{ active: topMetric === 'opens' }"
                :aria-pressed="topMetric === 'opens'"
                @click="topMetricPicked = 'opens'"
              >
                打开
              </button>
            </div>
          </template>
          <RankBarChart :items="topItems" :unit="topMetric === 'validReads' ? '次有效阅读' : '次打开'" />
          <template #table>
            <DataTable :columns="topColumns" :rows="topTableRows" max-height="320px">
              <template #cell-title="{ row }">
                <RouterLink
                  v-if="row.postId"
                  class="link"
                  :to="`/admin/posts/${row.postId}/edit`"
                  :title="String(row.title)"
                >
                  {{ row.title }}
                </RouterLink>
                <span v-else :title="String(row.title)">{{ row.title }}</span>
              </template>
            </DataTable>
          </template>
        </ChartPanel>

        <ChartPanel
          title="来源结构"
          hint="来源按 referrer / UTM 由服务端归类：直接/站内/搜索引擎/社交/外链/活动；只统计非机器人 page_view，Top 5 + 其他。"
          :loading="overviewLoading"
          :error="overviewError"
          :empty="sourceEmpty"
          :empty-title="overview?.hasData ? '暂无来源数据' : '数据积累中'"
          empty-text="埋点上线后开始积累；不把缺失来源伪造成「直接访问」。"
          :has-data="Boolean(overview)"
          @retry="reloadOverview"
        >
          <ShareChart :items="sourceItems" unit="次浏览" />
          <template #table>
            <DataTable :columns="sourceColumns" :rows="sourceRows" />
          </template>
        </ChartPanel>
      </div>

      <ChartPanel
        title="最近访问（最近 10 条）"
        hint="来自访问明细接口（AdminOnly）；IP 已脱敏展示，完整 IP 仅在 AdminOnly 安全场景提供。仅展示最近 10 条，完整列表见访问明细。"
        :loading="visitsLoading"
        :error="visitsError"
        :empty="recentVisitsEmpty"
        :empty-title="visits?.hasData ? '暂无访问明细' : '数据积累中'"
        :empty-text="recentVisitsEmptyText"
        :has-data="Boolean(visits)"
        :default-view="'table'"
        table-available
        @retry="reloadVisits"
      >
        <DataTable :columns="recentVisitColumns" :rows="recentVisitRows" :empty-text="'暂无访问明细'">
          <template #cell-path="{ row }">
            <span :title="String(row.fullPath)">{{ row.path }}</span>
          </template>
        </DataTable>
        <template #table>
          <DataTable :columns="recentVisitColumns" :rows="recentVisitRows" :empty-text="'暂无访问明细'">
            <template #cell-path="{ row }">
              <span :title="String(row.fullPath)">{{ row.path }}</span>
            </template>
          </DataTable>
        </template>
      </ChartPanel>

      <p class="analytics-note">
        数据说明：以上为第一方匿名埋点聚合结果（不含管理员/作者登录态与私密路径流量）；Adblock/拦截会造成少计。
        历史累计浏览为 Posts.ViewCount 旧口径，仅展示在「内容」页签与内容快照，不参与 PV/有效阅读等新口径指标。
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

.snapshot-panel {
  transition: none;
}

.snapshot-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(140px, 1fr));
  gap: var(--space-3);
}

.snapshot-item {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
  padding: var(--space-3);
  border: 1px solid var(--border-subtle);
  border-radius: var(--radius-md);
  background: color-mix(in srgb, var(--bg-raised) 50%, transparent);
}

.snapshot-label {
  font: var(--text-caption);
  color: var(--text-muted);
}

.snapshot-value {
  font: var(--text-body);
  font-weight: 700;
  color: var(--text-strong);
  font-variant-numeric: tabular-nums;
}

.snapshot-skeleton {
  min-height: 64px;
  background: var(--bg-raised);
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
.chart-note {
  font: var(--text-caption);
  color: var(--text-subtle);
  white-space: nowrap;
}

.metric-toggle {
  display: inline-flex;
  gap: 2px;
  padding: 2px;
  border: 1px solid var(--border-default);
  border-radius: 999px;
  background: var(--bg-raised);
}

.metric-btn {
  padding: 2px 10px;
  border: none;
  border-radius: 999px;
  background: transparent;
  font: var(--text-caption);
  color: var(--text-muted);
  cursor: pointer;
  white-space: nowrap;
}
.metric-btn.active {
  background: color-mix(in srgb, var(--brand-500) 16%, transparent);
  color: var(--brand-500);
  font-weight: 600;
}

.banner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-3);
  flex-wrap: wrap;
}

.analytics-note {
  margin: 0;
  font: var(--text-caption);
  color: var(--text-subtle);
  line-height: 1.7;
}
</style>
