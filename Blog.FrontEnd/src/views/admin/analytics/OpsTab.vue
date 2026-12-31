<script setup lang="ts">
import { computed } from 'vue'
import { getAnalyticsOps } from '@/api/analytics'
import { useAnalyticsContext } from '@/composables/analyticsContext'
import { useAnalyticsQuery } from '@/composables/useAnalyticsQuery'
import KpiCard from '@/components/admin/analytics/KpiCard.vue'
import ChartPanel from '@/components/admin/analytics/ChartPanel.vue'
import DataTable from '@/components/admin/analytics/DataTable.vue'
import AnalyticsMetaLine from '@/components/admin/analytics/AnalyticsMetaLine.vue'
import LineTrendChart from '@/components/admin/charts/LineTrendChart.vue'
import {
  formatDateTimeInZone,
  formatDurationMs,
  formatNumber,
  formatPercent,
  sampleSufficient,
} from '@/utils/analyticsFormat'
import type { OpsRequestRouteDto } from '@/types'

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
    getAnalyticsOps({ from: ctx.range.value.from, to: ctx.range.value.to, signal }),
  deps,
)

const timezone = computed(() => data.value?.timezone ?? 'Asia/Shanghai')

type KpiTone = 'default' | 'brand' | 'success' | 'warning' | 'danger'

interface KpiCardView {
  key: string
  label: string
  value: string
  tone: KpiTone
  note: string
}

const botCard = computed(() => {
  const p = data.value?.pipeline
  if (!data.value) return { value: '—', note: '' }
  const total = (p?.bots.botPageViews ?? 0) + (p?.bots.humanPageViews ?? 0)
  if (total === 0) return { value: '—', note: p?.hasData ? '区间内暂无页面浏览' : '区间内暂无事件' }
  if (!sampleSufficient(total)) {
    return { value: '—', note: `样本不足（${formatNumber(total)} 次页面浏览）` }
  }
  return {
    value: formatPercent(p?.bots.botRatio ?? null),
    note: `机器人 ${formatNumber(p?.bots.botPageViews ?? 0)} / 人类 ${formatNumber(p?.bots.humanPageViews ?? 0)}`,
  }
})

const pipelineCards = computed(() => {
  const p = data.value?.pipeline
  if (!p) return []
  return [
    {
      key: 'total',
      label: '事件总量',
      value: formatNumber(p.totalEventCount),
      note: '',
    },
    {
      key: 'eventsInRange',
      label: '区间内事件数',
      value: formatNumber(p.eventsInRange),
      note: p.hasData ? '' : '区间内暂无事件',
    },
    {
      key: 'earliest',
      label: '最早事件时间',
      value: p.earliestEventAt ? formatDateTimeInZone(p.earliestEventAt, timezone.value) : '—',
      note: '',
    },
    {
      key: 'latest',
      label: '最近事件时间',
      value: p.latestEventAt ? formatDateTimeInZone(p.latestEventAt, timezone.value) : '—',
      note: '',
    },
    {
      key: 'retention',
      label: '事件保留期',
      value: `${formatNumber(p.retentionDays)} 天`,
      note: '',
    },
  ]
})

/* ---- 请求指标 ---- */
const SOURCE_LABELS: Record<string, string> = { webapi: 'WebApi', ssr: 'SSR' }
function sourceLabel(source: string): string {
  return SOURCE_LABELS[source] ?? source
}

const requestCards = computed<KpiCardView[]>(() => {
  const m = data.value?.requestMetrics
  if (!m) return []
  const hasRequests = m.totalRequests > 0
  return [
    {
      key: 'total',
      label: '请求总数',
      value: formatNumber(m.totalRequests),
      tone: 'brand',
      note: '',
    },
    {
      key: 'clientErrors',
      label: '4xx 客户端错误',
      value: formatNumber(m.clientErrors),
      tone: m.clientErrors > 0 ? 'warning' : 'default',
      note: '',
    },
    {
      key: 'serverErrors',
      label: '5xx 服务端错误',
      value: formatNumber(m.serverErrors),
      tone: m.serverErrors > 0 ? 'danger' : 'default',
      note: '',
    },
    {
      key: 'rateLimited',
      label: '429 限流',
      value: formatNumber(m.rateLimited),
      tone: m.rateLimited > 0 ? 'warning' : 'default',
      note: '',
    },
    {
      key: 'averageDuration',
      label: '平均耗时',
      value: hasRequests ? formatDurationMs(m.averageDurationMs) : '—',
      tone: 'default',
      note: hasRequests ? '' : '区间内暂无请求',
    },
    {
      key: 'maxDuration',
      label: '最大耗时',
      value: hasRequests ? formatDurationMs(m.maxDurationMs) : '—',
      tone: 'default',
      note: hasRequests ? '' : '区间内暂无请求',
    },
  ]
})

const requestTrendLabels = computed(() => (data.value?.requestMetrics.trend ?? []).map((p) => p.date))
const requestTrendSeries = computed(() => {
  const list = data.value?.requestMetrics.trend ?? []
  return [
    { key: 'requests', name: '请求数', values: list.map((p) => p.requests) },
    { key: 'clientErrors', name: '4xx', values: list.map((p) => p.clientErrors) },
    { key: 'serverErrors', name: '5xx', values: list.map((p) => p.serverErrors) },
    { key: 'rateLimited', name: '429', values: list.map((p) => p.rateLimited) },
  ]
})
const requestTrendEmpty = computed(() => (data.value?.requestMetrics.trend.length ?? 0) === 0)
const requestTrendRows = computed(
  () =>
    (data.value?.requestMetrics.trend ?? []).map((p) => ({
      date: p.date,
      requests: p.requests,
      clientErrors: p.clientErrors,
      serverErrors: p.serverErrors,
      rateLimited: p.rateLimited,
    })) as Record<string, unknown>[],
)
const requestTrendColumns = [
  { key: 'date', label: '日期' },
  { key: 'requests', label: '请求数', align: 'right' as const },
  { key: 'clientErrors', label: '4xx（不含 429）', align: 'right' as const },
  { key: 'serverErrors', label: '5xx', align: 'right' as const },
  { key: 'rateLimited', label: '429', align: 'right' as const },
]

function routeRows(list: OpsRequestRouteDto[] | undefined): Record<string, unknown>[] {
  return (list ?? []).map((r) => ({
    source: sourceLabel(r.source),
    route: r.route,
    method: r.method,
    requests: r.requests,
    clientErrors: r.clientErrors,
    serverErrors: r.serverErrors,
    rateLimited: r.rateLimited,
    averageDurationMs: formatDurationMs(r.averageDurationMs),
    maxDurationMs: formatDurationMs(r.maxDurationMs),
  }))
}
const routeColumns = [
  { key: 'source', label: '来源' },
  { key: 'route', label: '路由', mono: true },
  { key: 'method', label: '方法', mono: true },
  { key: 'requests', label: '请求数', align: 'right' as const },
  { key: 'clientErrors', label: '4xx', align: 'right' as const },
  { key: 'serverErrors', label: '5xx', align: 'right' as const },
  { key: 'rateLimited', label: '429', align: 'right' as const },
  { key: 'averageDurationMs', label: '平均耗时', align: 'right' as const },
  { key: 'maxDurationMs', label: '最大耗时', align: 'right' as const },
]
const topRouteRows = computed(() => routeRows(data.value?.requestMetrics.topRoutes))
const slowRouteRows = computed(() => routeRows(data.value?.requestMetrics.slowRoutes))

/* ---- 安全事件 ---- */
const SECURITY_EVENT_LABELS: Record<string, string> = {
  login_failed: '登录失败',
  rate_limited: '限流触发',
}
function securityEventTypeLabel(type: string | null | undefined): string {
  if (!type) return '—'
  return SECURITY_EVENT_LABELS[type] ?? type
}

const securityCards = computed<KpiCardView[]>(() => {
  const s = data.value?.securityEvents
  if (!s) return []
  return [
    {
      key: 'total',
      label: '安全事件总数',
      value: formatNumber(s.totalEvents),
      tone: s.totalEvents > 0 ? 'warning' : 'default',
      note: s.totalEvents === 0 ? '区间内暂无安全事件' : '',
    },
    {
      key: 'loginFailed',
      label: '登录失败',
      value: formatNumber(s.loginFailedCount),
      tone: s.loginFailedCount > 0 ? 'danger' : 'default',
      note: '',
    },
    {
      key: 'rateLimited',
      label: '限流触发',
      value: formatNumber(s.rateLimitedCount),
      tone: s.rateLimitedCount > 0 ? 'warning' : 'default',
      note: '',
    },
  ]
})

const securityIpRows = computed(
  () =>
    (data.value?.securityEvents.topIps ?? []).map((ip) => ({
      ipAddress: ip.ipAddress,
      eventCount: ip.eventCount,
      lastSeenAt: formatDateTimeInZone(ip.lastSeenAt, timezone.value),
      lastEventType: securityEventTypeLabel(ip.lastEventType),
    })) as Record<string, unknown>[],
)
const securityIpColumns = [
  { key: 'ipAddress', label: 'IP（完整）', mono: true },
  { key: 'eventCount', label: '事件数', align: 'right' as const },
  { key: 'lastSeenAt', label: '最近时间' },
  { key: 'lastEventType', label: '最近类型' },
]

const securityEventRows = computed(
  () =>
    (data.value?.securityEvents.recentEvents ?? []).map((e) => ({
      id: e.id,
      occurredAt: formatDateTimeInZone(e.occurredAt, timezone.value),
      eventType: securityEventTypeLabel(e.eventType),
      accountId: e.accountId ?? '—',
      detail: e.detail ?? '—',
    })) as Record<string, unknown>[],
)
const securityEventColumns = [
  { key: 'occurredAt', label: '时间' },
  { key: 'eventType', label: '类型' },
  { key: 'accountId', label: '账号', mono: true },
  { key: 'detail', label: '说明' },
]

/* ---- 操作审计 ---- */
const auditRows = computed(
  () =>
    (data.value?.auditLogs.recentEvents ?? []).map((a) => ({
      id: a.id,
      occurredAt: formatDateTimeInZone(a.occurredAt, timezone.value),
      actor: a.actorEmail ?? a.actorUserId ?? '—',
      action: a.action,
      target: a.targetId ? `${a.targetType} / ${a.targetId}` : a.targetType,
      summary: a.summary,
    })) as Record<string, unknown>[],
)
const auditColumns = [
  { key: 'occurredAt', label: '时间' },
  { key: 'actor', label: '操作者' },
  { key: 'action', label: '动作', mono: true },
  { key: 'target', label: '目标' },
  { key: 'summary', label: '摘要' },
]

/* ---- 账号与第三方登录 ---- */
const accountItems = computed(() => {
  const a = data.value?.accounts
  const links = data.value?.authorLinks
  if (!a || !links) return []
  return [
    { label: '账号总数', value: formatNumber(a.total) },
    { label: '启用', value: formatNumber(a.active) },
    { label: '停用', value: formatNumber(a.disabled) },
    { label: '管理员', value: formatNumber(a.admins) },
    { label: '作者账号', value: formatNumber(a.authors) },
    { label: '最近登录时间', value: a.latestLoginAt ? formatDateTimeInZone(a.latestLoginAt, timezone.value) : '—' },
    { label: '署名作者数', value: formatNumber(links.authorCount) },
    { label: '已关联账号的作者', value: formatNumber(links.linkedAuthorCount) },
    { label: '未关联账号的作者', value: formatNumber(links.authorsWithoutAccount) },
  ]
})

const PROVIDER_LABELS: Record<string, string> = { GitHub: 'GitHub', Feishu: '飞书' }

const externalLoginRows = computed(
  () =>
    (data.value?.externalLogins ?? []).map((item) => ({
      provider: PROVIDER_LABELS[item.provider] ?? item.provider,
      bindingCount: item.bindingCount,
      lastLoginAt: item.lastLoginAt ? formatDateTimeInZone(item.lastLoginAt, timezone.value) : '—',
    })) as Record<string, unknown>[],
)
const externalLoginColumns = [
  { key: 'provider', label: '平台' },
  { key: 'bindingCount', label: '绑定数', align: 'right' as const },
  { key: 'lastLoginAt', label: '最近使用' },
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

      <section class="panel" aria-labelledby="ops-requests-title">
        <div class="panel-head">
          <div>
            <h2 id="ops-requests-title" class="panel-title">请求指标（WebApi + SSR）</h2>
          </div>
        </div>
        <div class="kpi-grid">
          <KpiCard
            v-for="card in requestCards"
            :key="card.key"
            :label="card.label"
            :value="card.value"
            :tone="card.tone"
            :note="card.note"
          />
        </div>
      </section>

      <ChartPanel
        title="请求趋势（请求数 / 4xx / 5xx / 429）"
        :loading="loading"
        :error="error"
        :empty="requestTrendEmpty"
        empty-title="暂无请求趋势"
        empty-text="所选区间暂无请求趋势"
        :has-data="Boolean(data)"
        :default-view="data.requestMetrics.trend.length > 0 ? 'chart' : 'table'"
        @retry="reload"
      >
        <LineTrendChart :labels="requestTrendLabels" :series="requestTrendSeries" unit="次" />
        <template #table>
          <DataTable :columns="requestTrendColumns" :rows="requestTrendRows" max-height="320px" />
        </template>
      </ChartPanel>

      <div class="analytics-grid two-cols">
        <section class="panel" aria-labelledby="ops-top-routes-title">
          <div class="panel-head">
            <div>
              <h2 id="ops-top-routes-title" class="panel-title">Top 路由（按请求数）</h2>
            </div>
          </div>
          <DataTable
            :columns="routeColumns"
            :rows="topRouteRows"
            empty-text="所选区间暂无请求指标"
            max-height="360px"
          />
        </section>

        <section class="panel" aria-labelledby="ops-slow-routes-title">
          <div class="panel-head">
            <div>
              <h2 id="ops-slow-routes-title" class="panel-title">最慢路由（按最大耗时）</h2>
            </div>
          </div>
          <DataTable
            :columns="routeColumns"
            :rows="slowRouteRows"
            empty-text="所选区间暂无请求指标"
            max-height="360px"
          />
        </section>
      </div>

      <section class="panel" aria-labelledby="ops-security-title">
        <div class="panel-head">
          <div>
            <h2 id="ops-security-title" class="panel-title">安全事件（登录失败 / 限流）</h2>
          </div>
        </div>
        <div class="kpi-grid">
          <KpiCard
            v-for="card in securityCards"
            :key="card.key"
            :label="card.label"
            :value="card.value"
            :tone="card.tone"
            :note="card.note"
          />
        </div>
      </section>

      <div class="analytics-grid two-cols">
        <section class="panel" aria-labelledby="ops-security-ips-title">
          <div class="panel-head">
            <div>
              <h2 id="ops-security-ips-title" class="panel-title">
                Top IP（完整 IP）
                <span class="badge badge-pill badge-brand">{{ formatNumber(data.securityEvents.topIps.length) }} 个</span>
              </h2>
            </div>
          </div>
          <DataTable
            :columns="securityIpColumns"
            :rows="securityIpRows"
            row-key="ipAddress"
            empty-text="所选区间暂无安全事件 IP"
            max-height="320px"
          />
        </section>

        <section class="panel" aria-labelledby="ops-security-recent-title">
          <div class="panel-head">
            <div>
              <h2 id="ops-security-recent-title" class="panel-title">
                最近安全事件
                <span class="badge badge-pill badge-brand">{{ formatNumber(data.securityEvents.recentEvents.length) }} 条</span>
              </h2>
            </div>
          </div>
          <DataTable
            :columns="securityEventColumns"
            :rows="securityEventRows"
            row-key="id"
            empty-text="所选区间暂无安全事件"
            max-height="360px"
          >
            <template #cell-detail="{ row }">
              <span class="wrap-cell" :title="String(row.detail)">{{ row.detail }}</span>
            </template>
          </DataTable>
          <p
            v-if="data.securityEvents.totalEvents > data.securityEvents.recentEvents.length"
            class="result-count-note"
          >
            共 {{ formatNumber(data.securityEvents.totalEvents) }} 条，仅展示最近
            {{ formatNumber(data.securityEvents.recentEvents.length) }} 条。
          </p>
        </section>
      </div>

      <section class="panel" aria-labelledby="ops-audit-title">
        <div class="panel-head">
          <div>
              <h2 id="ops-audit-title" class="panel-title">
                操作审计（最近日志）
                <span class="badge badge-pill badge-brand">{{ formatNumber(data.auditLogs.totalEvents) }} 条</span>
              </h2>
            </div>
        </div>
        <DataTable
          :columns="auditColumns"
          :rows="auditRows"
          row-key="id"
          empty-text="所选区间暂无操作审计"
          max-height="360px"
        >
          <template #cell-summary="{ row }">
            <span class="wrap-cell" :title="String(row.summary)">{{ row.summary }}</span>
          </template>
        </DataTable>
        <p
          v-if="data.auditLogs.totalEvents > data.auditLogs.recentEvents.length"
          class="result-count-note"
        >
          共 {{ formatNumber(data.auditLogs.totalEvents) }} 条，仅展示最近
          {{ formatNumber(data.auditLogs.recentEvents.length) }} 条。
        </p>
      </section>

      <section class="panel" aria-labelledby="ops-pipeline-title">
        <div class="panel-head">
          <div>
            <h2 id="ops-pipeline-title" class="panel-title">采集管道健康</h2>
          </div>
        </div>
        <div class="kpi-grid">
          <KpiCard
            v-for="card in pipelineCards"
            :key="card.key"
            :label="card.label"
            :value="card.value"
            :note="card.note"
          />
          <KpiCard
            label="机器人访问占比"
            :value="botCard.value"
            :note="botCard.note"
            tone="warning"
          />
        </div>
      </section>

      <div class="analytics-grid two-cols">
        <section class="panel" aria-labelledby="ops-accounts-title">
          <div class="panel-head">
            <div>
              <h2 id="ops-accounts-title" class="panel-title">账号与作者</h2>
            </div>
          </div>
          <div class="stat-grid">
            <div v-for="item in accountItems" :key="item.label" class="stat-item">
              <span class="stat-label">{{ item.label }}</span>
              <span class="stat-value">{{ item.value }}</span>
            </div>
          </div>
        </section>

        <section class="panel" aria-labelledby="ops-external-title">
          <div class="panel-head">
            <div>
              <h2 id="ops-external-title" class="panel-title">第三方登录绑定</h2>
            </div>
          </div>
          <DataTable
            :columns="externalLoginColumns"
            :rows="externalLoginRows"
            empty-text="暂无第三方登录绑定"
          />
        </section>
      </div>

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
  display: flex;
  align-items: center;
  gap: var(--space-2);
  flex-wrap: wrap;
  margin: 0;
  font: var(--text-body);
  font-weight: 700;
  color: var(--text-strong);
}
.result-count-note {
  margin: var(--space-3) 0 0;
  font: var(--text-caption);
  color: var(--text-subtle);
}
.wrap-cell {
  display: inline-block;
  max-width: 420px;
  white-space: normal;
  overflow-wrap: anywhere;
}
.stat-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(130px, 1fr));
  gap: var(--space-2);
}
.stat-item {
  display: flex;
  flex-direction: column;
  gap: 2px;
  padding: var(--space-2) var(--space-3);
  border: 1px solid var(--border-subtle);
  border-radius: var(--radius-sm);
  background: color-mix(in srgb, var(--bg-raised) 50%, transparent);
}
.stat-label {
  font: var(--text-caption);
  color: var(--text-muted);
}
.stat-value {
  font: var(--text-body-sm);
  font-weight: 700;
  color: var(--text-strong);
  font-variant-numeric: tabular-nums;
  overflow-wrap: anywhere;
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
