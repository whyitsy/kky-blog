<script setup lang="ts">
import { computed } from 'vue'
import { getAnalyticsSearch } from '@/api/analytics'
import { useAnalyticsContext } from '@/composables/analyticsContext'
import { useAnalyticsQuery } from '@/composables/useAnalyticsQuery'
import KpiCard from '@/components/admin/analytics/KpiCard.vue'
import ChartPanel from '@/components/admin/analytics/ChartPanel.vue'
import DataTable from '@/components/admin/analytics/DataTable.vue'
import AnalyticsMetaLine from '@/components/admin/analytics/AnalyticsMetaLine.vue'
import RankBarChart from '@/components/admin/charts/RankBarChart.vue'
import {
  displayRate,
  formatDateTimeInZone,
  formatNumber,
  sampleSufficient,
  truncatePath,
} from '@/utils/analyticsFormat'

const ctx = useAnalyticsContext()
const deps = [
  () => ctx.range.value.from,
  () => ctx.range.value.to,
  () => ctx.refreshKey.value,
]

const {
  data,
  loading,
  error,
  lastUpdated,
  reload,
} = useAnalyticsQuery(
  (signal) =>
    getAnalyticsSearch({ from: ctx.range.value.from, to: ctx.range.value.to, signal }),
  deps,
)

const hasData = computed(() => data.value?.hasData === true)
const timezone = computed(() => data.value?.timezone ?? 'Asia/Shanghai')

const zeroResultRateCard = computed(() => {
  const s = data.value
  if (!s || !hasData.value) return { value: '—', note: '暂无数据', insufficient: false }
  if (s.totalSearches === 0) return { value: '—', note: '区间内没有站内搜索', insufficient: false }
  if (!sampleSufficient(s.totalSearches)) {
    return { value: '—', note: `样本不足（${formatNumber(s.totalSearches)} 次搜索）`, insufficient: true }
  }
  return {
    value: displayRate(s.zeroResultRate, s.totalSearches) ?? '—',
    note: `零结果 ${formatNumber(s.zeroResultSearches)} / 搜索 ${formatNumber(s.totalSearches)}`,
    insufficient: false,
  }
})

const clickRateCard = computed(() => {
  const s = data.value
  if (!s || !hasData.value) return { value: '—', note: '暂无数据', insufficient: false }
  if (s.searchesWithResults === 0) {
    return { value: '—', note: '区间内没有有结果的搜索（分母为 0）', insufficient: false }
  }
  if (!sampleSufficient(s.searchesWithResults)) {
    return {
      value: '—',
      note: `样本不足（${formatNumber(s.searchesWithResults)} 次有结果搜索）`,
      insufficient: true,
    }
  }
  return {
    value: displayRate(s.clickRate, s.searchesWithResults) ?? '—',
    note: `有点击 ${formatNumber(s.searchesWithClick)} / 有结果搜索 ${formatNumber(s.searchesWithResults)}`,
    insufficient: false,
  }
})

const topQueryItems = computed(() =>
  (data.value?.topQueries ?? []).map((q) => ({ name: q.query, value: q.count })),
)
const topQueryRows = computed(
  () =>
    (data.value?.topQueries ?? []).map((q) => ({
      query: q.query,
      count: q.count,
      zeroResultCount: q.zeroResultCount,
    })) as Record<string, unknown>[],
)
const topQueryColumns = [
  { key: 'query', label: '搜索词' },
  { key: 'count', label: '搜索次数', align: 'right' as const },
  { key: 'zeroResultCount', label: '其中零结果', align: 'right' as const },
]

const zeroQueryRows = computed(
  () =>
    (data.value?.zeroResultQueries ?? []).map((q) => ({
      query: q.query,
      count: q.count,
    })) as Record<string, unknown>[],
)
const zeroQueryColumns = [
  { key: 'query', label: '零结果搜索词' },
  { key: 'count', label: '次数', align: 'right' as const },
]

const recentRows = computed(
  () =>
    (data.value?.recentSearches ?? []).map((s) => ({
      query: s.query,
      resultCount: s.resultCount ?? '—',
      occurredAt: formatDateTimeInZone(s.occurredAt, timezone.value),
      path: truncatePath(s.path, 28),
      fullPath: s.path ?? '',
    })) as Record<string, unknown>[],
)
const recentColumns = [
  { key: 'query', label: '搜索词' },
  { key: 'resultCount', label: '结果数', align: 'right' as const },
  { key: 'occurredAt', label: '时间' },
  { key: 'path', label: '路径' },
]
</script>

<template>
  <div class="analytics-tab">
    <div v-if="error && !data" class="banner banner-error" role="alert">
      <span>{{ error }}</span>
      <button type="button" class="btn btn-ghost btn-sm" @click="reload">重试</button>
    </div>

    <div v-else-if="loading && !data" class="skeleton-wrap" aria-hidden="true">
      <div class="skeleton-kpi-row">
        <span v-for="n in 6" :key="n" class="skeleton-kpi shimmer" />
      </div>
      <span class="skeleton-block shimmer" />
    </div>

    <template v-else-if="data">
      <div v-if="error" class="banner banner-error" role="alert">
        <span>{{ error }}</span>
        <button type="button" class="btn btn-ghost btn-sm" @click="reload">重试</button>
      </div>

      <AnalyticsMetaLine
        :timezone="data.timezone"
        :data-since="data.dataSince"
        :updated-at="lastUpdated"
      />

      <div class="kpi-grid">
        <KpiCard
          label="站内搜索次数"
          :value="hasData ? formatNumber(data.totalSearches) : '—'"
          :note="hasData ? '' : '暂无数据'"
          tone="brand"
        />
        <KpiCard
          label="有结果搜索"
          :value="hasData ? formatNumber(data.searchesWithResults) : '—'"
          :note="hasData ? '' : '暂无数据'"
        />
        <KpiCard
          label="零结果搜索"
          :value="hasData ? formatNumber(data.zeroResultSearches) : '—'"
          :note="hasData ? '' : '暂无数据'"
          tone="warning"
        />
        <KpiCard
          label="零结果率"
          :value="zeroResultRateCard.value"
          :note="zeroResultRateCard.note"
          :insufficient="zeroResultRateCard.insufficient"
          tone="warning"
        />
        <KpiCard
          label="有点击搜索"
          :value="hasData ? formatNumber(data.searchesWithClick) : '—'"
          :note="hasData ? '' : '暂无数据'"
          tone="success"
        />
        <KpiCard
          label="搜索点击率（按搜索计）"
          :value="clickRateCard.value"
          :note="clickRateCard.note"
          :insufficient="clickRateCard.insufficient"
          tone="success"
        />
      </div>

      <div class="analytics-grid two-cols">
        <ChartPanel
          title="搜索词 Top"
          :loading="loading"
          :error="error"
          :empty="!data.topQueries.length"
          empty-title="暂无搜索词"
          empty-text="暂无数据"
          :has-data="Boolean(data)"
          @retry="reload"
        >
          <RankBarChart :items="topQueryItems" unit="次搜索" :label-max="16" />
          <template #table>
            <DataTable :columns="topQueryColumns" :rows="topQueryRows" max-height="320px" />
          </template>
        </ChartPanel>

        <ChartPanel
          title="零结果搜索词"
          :loading="loading"
          :error="error"
          :empty="!data.zeroResultQueries.length"
          empty-title="没有零结果搜索"
          empty-text="暂无数据"
          :has-data="Boolean(data)"
          :default-view="'table'"
          table-available
          @retry="reload"
        >
          <DataTable
            :columns="zeroQueryColumns"
            :rows="zeroQueryRows"
            empty-text="当前区间内没有零结果搜索"
            max-height="320px"
          >
            <template #cell-query="{ row }">
              <span class="zero-query" :title="String(row.query)">{{ row.query }}</span>
            </template>
          </DataTable>
          <template #table>
            <DataTable
              :columns="zeroQueryColumns"
              :rows="zeroQueryRows"
              empty-text="当前区间内没有零结果搜索"
              max-height="320px"
            >
              <template #cell-query="{ row }">
                <span class="zero-query" :title="String(row.query)">{{ row.query }}</span>
              </template>
            </DataTable>
          </template>
        </ChartPanel>
      </div>

      <section class="panel" aria-labelledby="recent-search-title">
        <div class="panel-head">
          <div>
            <h2 id="recent-search-title" class="panel-title">最近搜索</h2>
          </div>
        </div>
        <DataTable
          :columns="recentColumns"
          :rows="recentRows"
          empty-text="所选区间暂无搜索记录"
          max-height="360px"
        >
          <template #cell-path="{ row }">
            <span :title="String(row.fullPath)">{{ row.path }}</span>
          </template>
        </DataTable>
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
.panel-title {
  margin: 0;
  font: var(--text-body);
  font-weight: 700;
  color: var(--text-strong);
}
.zero-query {
  color: var(--status-warning);
  font-weight: 600;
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
