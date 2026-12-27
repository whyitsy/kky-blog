<script setup lang="ts">
import { computed, ref } from 'vue'
import { getAnalyticsAudience } from '@/api/analytics'
import { useAnalyticsContext } from '@/composables/analyticsContext'
import { useAnalyticsQuery } from '@/composables/useAnalyticsQuery'
import KpiCard from '@/components/admin/analytics/KpiCard.vue'
import ChartPanel from '@/components/admin/analytics/ChartPanel.vue'
import DataTable from '@/components/admin/analytics/DataTable.vue'
import AnalyticsMetaLine from '@/components/admin/analytics/AnalyticsMetaLine.vue'
import RankBarChart from '@/components/admin/charts/RankBarChart.vue'
import ShareChart from '@/components/admin/charts/ShareChart.vue'
import HeatmapChart from '@/components/admin/charts/HeatmapChart.vue'
import FunnelChart from '@/components/admin/charts/FunnelChart.vue'
import {
  RATE_SAMPLE_THRESHOLD,
  breakdownLabel,
  formatDurationMs,
  formatNumber,
  formatPercent,
  sampleSufficient,
  topNAndOther,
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
    getAnalyticsAudience({ from: ctx.range.value.from, to: ctx.range.value.to, signal }),
  deps,
)

const hasData = computed(() => data.value?.hasData === true)

/* ---- 设备/浏览器/系统切换 ---- */
type DeviceDim = 'devices' | 'browsers' | 'os'
const DEVICE_DIMS: { key: DeviceDim; label: string; kind: 'device' | 'browser' | 'os' }[] = [
  { key: 'devices', label: '设备类型', kind: 'device' },
  { key: 'browsers', label: '浏览器', kind: 'browser' },
  { key: 'os', label: '操作系统', kind: 'os' },
]
const deviceDim = ref<DeviceDim>('devices')
const activeDevice = computed(() => DEVICE_DIMS.find((d) => d.key === deviceDim.value) ?? DEVICE_DIMS[0])
const deviceRaw = computed(() => data.value?.[deviceDim.value] ?? [])
const deviceItems = computed(() =>
  topNAndOther(
    deviceRaw.value.map((item) => ({
      name: breakdownLabel(activeDevice.value.kind, item.key),
      value: item.pv,
    })),
    5,
  ),
)
const deviceRows = computed(
  () =>
    deviceRaw.value.map((item) => ({
      name: breakdownLabel(activeDevice.value.kind, item.key),
      pv: item.pv,
      uv: item.uv,
    })) as Record<string, unknown>[],
)
const deviceEmpty = computed(() => !data.value || deviceRaw.value.length === 0)
const breakdownColumns = [
  { key: 'name', label: '类型' },
  { key: 'pv', label: 'PV', align: 'right' as const },
  { key: 'uv', label: 'UV', align: 'right' as const },
]

/* ---- 新老访客 ---- */
const newVsReturningTotal = computed(() => {
  const n = data.value?.newVsReturning
  return (n?.newVisitors ?? 0) + (n?.returningVisitors ?? 0)
})
const newVsReturningItems = computed(() => {
  const n = data.value?.newVsReturning
  return [
    { name: '新访客', value: n?.newVisitors ?? 0 },
    { name: '回访访客', value: n?.returningVisitors ?? 0 },
  ]
})
const newVsReturningRows = computed(() => {
  const n = data.value?.newVsReturning
  const total = newVsReturningTotal.value
  return [
    { kind: '新访客', visitors: n?.newVisitors ?? 0, ratio: formatPercent(total > 0 ? (n?.newVisitors ?? 0) / total : null) },
    { kind: '回访访客', visitors: n?.returningVisitors ?? 0, ratio: formatPercent(total > 0 ? (n?.returningVisitors ?? 0) / total : null) },
  ] as Record<string, unknown>[]
})
const newVsReturningColumns = [
  { key: 'kind', label: '类型' },
  { key: 'visitors', label: '访客数', align: 'right' as const },
  { key: 'ratio', label: '占比', align: 'right' as const },
]
const newVsReturningNote = computed(() => {
  const n = data.value?.newVsReturning
  if (!n) return ''
  return n.fullHistoryAvailable
    ? `基于完整 ${n.windowDays} 天历史判定`
    : `基于已记录历史（不足 ${n.windowDays} 天），判定可能偏新`
})

/* ---- 活跃时段热力图 ---- */
const activeHourCells = computed(() =>
  (data.value?.activeHours ?? []).map((c) => ({ weekday: c.weekday, hour: c.hour, value: c.pv })),
)
const activeHourTotal = computed(() =>
  activeHourCells.value.reduce((sum, c) => sum + c.value, 0),
)
const activeHourEmpty = computed(() => !data.value || activeHourTotal.value === 0)
const activeHourSampleSmall = computed(
  () => activeHourTotal.value > 0 && !sampleSufficient(activeHourTotal.value),
)
const WEEKDAY_LABELS = ['周一', '周二', '周三', '周四', '周五', '周六', '周日']
const activeHourRows = computed(
  () =>
    [...(data.value?.activeHours ?? [])]
      .sort((a, b) => a.weekday - b.weekday || a.hour - b.hour)
      .map((c) => ({
        weekday: WEEKDAY_LABELS[c.weekday - 1] ?? String(c.weekday),
        hour: `${c.hour < 10 ? '0' : ''}${c.hour}:00`,
        pv: c.pv,
      })) as Record<string, unknown>[],
)
const activeHourColumns = [
  { key: 'weekday', label: '星期' },
  { key: 'hour', label: '小时' },
  { key: 'pv', label: '页面浏览', align: 'right' as const },
]

/* ---- 阅读时长直方图 ---- */
const dwellBuckets = computed(() => data.value?.dwellBuckets ?? [])
const dwellItems = computed(() => dwellBuckets.value.map((b) => ({ name: b.bucket, value: b.count })))
const dwellTotal = computed(() => dwellItems.value.reduce((sum, item) => sum + item.value, 0))
const dwellEmpty = computed(() => !data.value || dwellTotal.value === 0)
const dwellRows = computed(
  () => dwellBuckets.value.map((b) => ({ bucket: b.bucket, count: b.count })) as Record<string, unknown>[],
)
const dwellColumns = [
  { key: 'bucket', label: '停留时长分桶' },
  { key: 'count', label: '离页次数', align: 'right' as const },
]

/* ---- 阅读漏斗 ---- */
const funnel = computed(() => data.value?.readingFunnel)
const funnelStages = computed(() => [
  { name: '打开', value: funnel.value?.opens ?? 0 },
  { name: '有效阅读', value: funnel.value?.validReads ?? 0 },
  { name: '读完', value: funnel.value?.readsCompleted ?? 0 },
])
const funnelEmpty = computed(() => !data.value || (funnel.value?.opens ?? 0) === 0)
const funnelOpens = computed(() => funnel.value?.opens ?? 0)
const funnelRateText = computed(() => {
  const f = funnel.value
  if (!f || f.opens <= 0) return '暂无文章打开记录'
  if (!sampleSufficient(f.opens)) return `样本不足（<${RATE_SAMPLE_THRESHOLD} 次打开），仅展示绝对次数`
  return `有效阅读率 ${formatPercent(f.validReadRate)} · 读完率 ${formatPercent(f.readCompleteRate)}`
})
const funnelRows = computed(() => {
  const f = funnel.value
  const opens = f?.opens ?? 0
  const ratio = (value: number) =>
    opens <= 0 ? '—' : sampleSufficient(opens) ? formatPercent(value / opens) : '样本不足'
  return [
    { stage: '打开', value: opens, ratio: opens > 0 ? '100.0%' : '—' },
    { stage: '有效阅读', value: f?.validReads ?? 0, ratio: ratio(f?.validReads ?? 0) },
    { stage: '读完', value: f?.readsCompleted ?? 0, ratio: ratio(f?.readsCompleted ?? 0) },
  ] as Record<string, unknown>[]
})
const funnelColumns = [
  { key: 'stage', label: '阶段' },
  { key: 'value', label: '次数', align: 'right' as const },
  { key: 'ratio', label: '占打开比', align: 'right' as const },
]

/* ---- 地域 ---- */
type GeoDim = 'countries' | 'regions' | 'cities'
const GEO_DIMS: { key: GeoDim; label: string }[] = [
  { key: 'countries', label: '国家/地区' },
  { key: 'regions', label: '省份/区域' },
  { key: 'cities', label: '城市' },
]
const geoDim = ref<GeoDim>('countries')
interface GeoItem {
  label: string
  pv: number
  uv: number
}
const geoRaw = computed<GeoItem[]>(() => {
  const geo = data.value?.geo
  if (!geo) return []
  if (geoDim.value === 'countries') {
    return geo.countries.map((c) => ({ label: c.country || '未知', pv: c.pv, uv: c.uv }))
  }
  if (geoDim.value === 'regions') {
    return geo.regions.map((r) => ({
      label: [r.country, r.region].filter(Boolean).join(' / ') || '未知',
      pv: r.pv,
      uv: r.uv,
    }))
  }
  return geo.cities.map((c) => ({
    label: [c.country, c.region, c.city].filter(Boolean).join(' / ') || '未知',
    pv: c.pv,
    uv: c.uv,
  }))
})
const geoItems = computed(() =>
  topNAndOther(
    geoRaw.value.map((g) => ({ name: g.label, value: g.pv })),
    10,
  ),
)
const geoRows = computed(
  () => geoRaw.value.map((g) => ({ label: g.label, pv: g.pv, uv: g.uv })) as Record<string, unknown>[],
)
const geoColumns = [
  { key: 'label', label: '地区' },
  { key: 'pv', label: 'PV', align: 'right' as const },
  { key: 'uv', label: 'UV', align: 'right' as const },
]
const geoEmpty = computed(() => !data.value || geoRaw.value.length === 0)
const geoSampleSmall = computed(() => {
  const total = geoRaw.value.reduce((sum, g) => sum + g.pv, 0)
  return total > 0 && !sampleSufficient(total)
})

/* ---- KPI ---- */
const newVsReturningCard = computed(() => {
  const n = data.value?.newVsReturning
  const total = newVsReturningTotal.value
  if (!data.value || !hasData.value) return { value: '—', note: '埋点上线后开始积累' }
  if (total === 0) return { value: '—', note: '暂无访客' }
  if (!sampleSufficient(total)) return { value: '—', note: `样本不足（${formatNumber(total)} 位访客）` }
  return { value: formatPercent(n?.newRatio ?? null), note: `新访客 ${formatNumber(n?.newVisitors ?? 0)} / 回访 ${formatNumber(n?.returningVisitors ?? 0)}` }
})
const dwellMedianText = computed(() => formatDurationMs(data.value?.validReadDwellMedianMs ?? null))
const dwellAverageText = computed(() => formatDurationMs(data.value?.validReadDwellAverageMs ?? null))
</script>

<template>
  <div class="analytics-tab">
    <div v-if="error && !data" class="banner banner-error" role="alert">
      <span>{{ error }}</span>
      <button type="button" class="btn btn-ghost btn-sm" @click="reload">重试</button>
    </div>

    <div v-else-if="loading && !data" class="skeleton-wrap" aria-hidden="true">
      <div class="skeleton-kpi-row">
        <span v-for="n in 5" :key="n" class="skeleton-kpi shimmer" />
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
        :extra="data.hasData ? '' : '区间内暂无事件数据（埋点上线后开始积累）'"
      />

      <div class="kpi-grid">
        <KpiCard
          label="新访客"
          :value="hasData ? formatNumber(data.newVsReturning.newVisitors) : '—'"
          :note="hasData ? newVsReturningNote : '埋点上线后开始积累'"
          hint="统计区间开始前 180 天内无事件的 VisitorId 视为新访客；Cookie 清除/换设备会重复计新访客。"
          tone="brand"
        />
        <KpiCard
          label="回访访客"
          :value="hasData ? formatNumber(data.newVsReturning.returningVisitors) : '—'"
          :note="hasData ? newVsReturningNote : '埋点上线后开始积累'"
          hint="统计区间开始前 180 天内有事件记录的 VisitorId 视为回访；数据历史不足 180 天时标注「基于已记录历史」。"
        />
        <KpiCard
          label="新访客占比"
          :value="newVsReturningCard.value"
          :note="newVsReturningCard.note"
          hint="新访客 ÷ 区间 UV；样本不足 30 位访客时不显示百分比。"
          tone="brand"
        />
        <KpiCard
          label="有效阅读时长中位数"
          :value="hasData ? dwellMedianText : '—'"
          :note="hasData ? `均值 ${dwellAverageText}` : '埋点上线后开始积累'"
          hint="有效阅读（停留 ≥10 秒或滚动 ≥25%）的离页 dwell 中位数与均值；长尾明显，优先看中位数。"
          tone="success"
        />
        <KpiCard
          label="文章打开"
          :value="hasData ? formatNumber(funnelOpens) : '—'"
          :note="hasData ? funnelRateText : '埋点上线后开始积累'"
          hint="target_type=post 的 page_view；有效阅读 = 离页且停留 ≥10 秒或滚动 ≥25%；读完 = 滚动 ≥90%（嵌套口径）。"
          tone="success"
        />
      </div>

      <div class="analytics-grid two-cols">
        <ChartPanel
          title="设备 / 浏览器 / 操作系统"
          hint="PV=非机器人 page_view，UV=区间内去重访客；按维度切换查看 Top 5 + 其他，完整明细可切表格。"
          :loading="loading"
          :error="error"
          :empty="deviceEmpty"
          empty-title="暂无设备数据"
          empty-text="埋点上线后开始积累；设备/浏览器/系统由服务端解析 UA 得到。"
          :has-data="Boolean(data)"
          @retry="reload"
        >
          <template #actions>
            <div class="dim-toggle" role="group" aria-label="设备维度切换">
              <button
                v-for="dim in DEVICE_DIMS"
                :key="dim.key"
                type="button"
                class="metric-btn"
                :class="{ active: deviceDim === dim.key }"
                :aria-pressed="deviceDim === dim.key"
                @click="deviceDim = dim.key"
              >
                {{ dim.label }}
              </button>
            </div>
          </template>
          <RankBarChart :items="deviceItems" unit="次浏览" />
          <template #table>
            <DataTable :columns="breakdownColumns" :rows="deviceRows" />
          </template>
        </ChartPanel>

        <ChartPanel
          title="新访客 vs 回访"
          :hint="`新访客 = 区间开始前 180 天内无事件记录；${newVsReturningNote}。`"
          :loading="loading"
          :error="error"
          :empty="newVsReturningTotal === 0"
          empty-title="暂无访客数据"
          empty-text="埋点上线后开始积累；新访客判定基于已记录历史。"
          :has-data="Boolean(data)"
          @retry="reload"
        >
          <ShareChart :items="newVsReturningItems" unit="位访客" :max-slices="2" />
          <template #table>
            <DataTable :columns="newVsReturningColumns" :rows="newVsReturningRows" />
          </template>
        </ChartPanel>
      </div>

      <div class="analytics-grid two-cols">
        <ChartPanel
          title="阅读漏斗（打开 → 有效阅读 → 读完）"
          :hint="`嵌套口径：打开 ≥ 有效阅读 ≥ 读完；有效阅读=离页且停留 ≥10 秒或滚动 ≥25%，读完=滚动 ≥90%；${funnelRateText}。`"
          :loading="loading"
          :error="error"
          :empty="funnelEmpty"
          empty-title="暂无文章打开记录"
          empty-text="需要文章 page_view 与 page_leave 事件才能计算有效阅读/读完；没有离页事件不猜测。"
          :has-data="Boolean(data)"
          @retry="reload"
        >
          <FunnelChart :stages="funnelStages" />
          <template #table>
            <DataTable :columns="funnelColumns" :rows="funnelRows" />
          </template>
        </ChartPanel>

        <ChartPanel
          title="阅读时长分布（离页 dwell）"
          :hint="`按 page_leave 的 dwellMs 分桶统计（离页事件总数 ${formatNumber(dwellTotal)}）；中位数 ${dwellMedianText}，均值 ${dwellAverageText}；极端值在最后一桶封顶。`"
          :loading="loading"
          :error="error"
          :empty="dwellEmpty"
          empty-title="暂无离页时长数据"
          empty-text="reader 离开页面时才会上报 page_leave；没有离页事件时显示为空。"
          :has-data="Boolean(data)"
          @retry="reload"
        >
          <RankBarChart :items="dwellItems" :horizontal="false" unit="次离页" :label-max="8" />
          <template #table>
            <DataTable :columns="dwellColumns" :rows="dwellRows" />
          </template>
        </ChartPanel>
      </div>

      <ChartPanel
        title="活跃时段热力图（星期 × 小时）"
        :hint="`按站点时区（${data.timezone}）统计非机器人 page_view；共 ${formatNumber(activeHourTotal)} 次；样本 <30 时默认表格视图，避免小样本热力图误导。`"
        :loading="loading"
        :error="error"
        :empty="activeHourEmpty"
        empty-title="暂无活跃时段数据"
        empty-text="埋点上线后开始积累；没有事件时不绘制全 0 热力图。"
        :has-data="Boolean(data)"
        :default-view="activeHourSampleSmall ? 'table' : 'chart'"
        @retry="reload"
      >
        <template #actions>
          <span v-if="activeHourSampleSmall" class="chart-note">样本较小，默认表格</span>
        </template>
        <HeatmapChart :cells="activeHourCells" />
        <template #table>
          <DataTable :columns="activeHourColumns" :rows="activeHourRows" max-height="360px" />
        </template>
      </ChartPanel>

      <ChartPanel
        title="地域 Top（离线 IP 地理）"
        hint="地域来自离线 IP 库（仅解析 IPv4；IPv6/内网地址无地域信息），不做地图可视化；样本 <30 时默认表格。"
        :loading="loading"
        :error="error"
        :empty="geoEmpty"
        empty-title="暂无地域数据"
        empty-text="离线 IP 库未命中、内网访问或 IPv6 地址没有地域信息；不伪造地区。"
        :has-data="Boolean(data)"
        :default-view="geoSampleSmall ? 'table' : 'chart'"
        @retry="reload"
      >
        <template #actions>
          <div class="dim-toggle" role="group" aria-label="地域维度切换">
            <button
              v-for="dim in GEO_DIMS"
              :key="dim.key"
              type="button"
              class="metric-btn"
              :class="{ active: geoDim === dim.key }"
              :aria-pressed="geoDim === dim.key"
              @click="geoDim = dim.key"
            >
              {{ dim.label }}
            </button>
          </div>
          <span v-if="geoSampleSmall" class="chart-note">样本较小</span>
        </template>
        <RankBarChart :items="geoItems" unit="次浏览" :label-max="16" />
        <template #table>
          <DataTable :columns="geoColumns" :rows="geoRows" max-height="360px" />
        </template>
      </ChartPanel>

      <p class="analytics-note">
        说明：跳出会话/跳出率当前聚合接口未提供（缺少会话级离页判定），本页不展示估算值。
        比率类指标样本不足 {{ RATE_SAMPLE_THRESHOLD }} 时显示「样本不足」；所有时间分桶按站点时区 {{ data.timezone }} 计算。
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
.dim-toggle {
  display: inline-flex;
  gap: 2px;
  padding: 2px;
  border: 1px solid var(--border-default);
  border-radius: 999px;
  background: var(--bg-raised);
  flex-wrap: wrap;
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
