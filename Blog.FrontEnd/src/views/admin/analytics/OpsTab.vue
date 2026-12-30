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
  hint: string
  tone: KpiTone
  note: string
}

const botCard = computed(() => {
  const p = data.value?.pipeline
  if (!data.value) return { value: '—', note: '' }
  const total = (p?.bots.botPageViews ?? 0) + (p?.bots.humanPageViews ?? 0)
  if (total === 0) return { value: '—', note: p?.hasData ? '区间内暂无 page_view' : '区间内暂无事件' }
  if (!sampleSufficient(total)) {
    return { value: '—', note: `样本不足（${formatNumber(total)} 次 page_view）` }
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
      label: '事件总量（全表）',
      value: formatNumber(p.totalEventCount),
      hint: `AnalyticsEvents 全表行数（含机器人、含所有时间；保留 ${formatNumber(p.retentionDays)} 天）。`,
      note: '',
    },
    {
      key: 'eventsInRange',
      label: '区间内事件数',
      value: formatNumber(p.eventsInRange),
      hint: '所选时间区间内的全部事件行数（含机器人）。',
      note: p.hasData ? '' : '区间内暂无事件',
    },
    {
      key: 'earliest',
      label: '最早事件时间',
      value: p.earliestEventAt ? formatDateTimeInZone(p.earliestEventAt, timezone.value) : '—',
      hint: `按站点时区 ${timezone.value} 展示；全表最早事件。`,
      note: '',
    },
    {
      key: 'latest',
      label: '最近事件时间',
      value: p.latestEventAt ? formatDateTimeInZone(p.latestEventAt, timezone.value) : '—',
      hint: `按站点时区 ${timezone.value} 展示；全表最近事件。`,
      note: '',
    },
    {
      key: 'retention',
      label: '事件保留期',
      value: `${formatNumber(p.retentionDays)} 天`,
      hint: '原始事件与原始 IP 同周期保留（裁定 A08/A09）；过期由后台任务分批清理。',
      note: '',
    },
  ]
})

/* ---- Phase 3 数据源接入状态 ---- */
const sourceBadges = computed(() => {
  const s = data.value?.sources
  if (!s) return []
  return [
    { key: 'requestMetrics', label: '请求指标', ok: s.requestMetrics },
    { key: 'securityEvents', label: '安全事件', ok: s.securityEvents },
    { key: 'seoRouteEvents', label: 'SSR 路由事件', ok: s.seoRouteEvents },
    { key: 'auditLogs', label: '操作审计', ok: s.auditLogs },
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
      hint: '所选区间内 WebApi 与 SSR 上报的请求总数；按小时桶聚合，/api/internal 内部上报不计入，不记录 query/IP/UA。',
      tone: 'brand',
      note: '',
    },
    {
      key: 'clientErrors',
      label: '4xx 客户端错误',
      value: formatNumber(m.clientErrors),
      hint: 'HTTP 4xx 请求数，不含 429（429 单独统计）。',
      tone: m.clientErrors > 0 ? 'warning' : 'default',
      note: '',
    },
    {
      key: 'serverErrors',
      label: '5xx 服务端错误',
      value: formatNumber(m.serverErrors),
      hint: 'HTTP 5xx 请求数；未处理异常按 500 计入。',
      tone: m.serverErrors > 0 ? 'danger' : 'default',
      note: '',
    },
    {
      key: 'rateLimited',
      label: '429 限流',
      value: formatNumber(m.rateLimited),
      hint: 'HTTP 429 限流响应数；不计入 4xx 客户端错误。',
      tone: m.rateLimited > 0 ? 'warning' : 'default',
      note: '',
    },
    {
      key: 'averageDuration',
      label: '平均耗时',
      value: hasRequests ? formatDurationMs(m.averageDurationMs) : '—',
      hint: '区间内请求总耗时 ÷ 请求总数；无请求时显示 —，不伪造 0 ms。',
      tone: 'default',
      note: hasRequests ? '' : '区间内暂无请求',
    },
    {
      key: 'maxDuration',
      label: '最大耗时',
      value: hasRequests ? formatDurationMs(m.maxDurationMs) : '—',
      hint: '区间内单次请求最大耗时；无请求时显示 —。',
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
      hint: '所选区间内登录失败、限流触发等安全事件总数；仅 Admin 可见，接口不缓存、不导出、不写应用日志。',
      tone: s.totalEvents > 0 ? 'warning' : 'default',
      note: s.totalEvents === 0 ? '区间内暂无安全事件' : '',
    },
    {
      key: 'loginFailed',
      label: '登录失败',
      value: formatNumber(s.loginFailedCount),
      hint: 'event_type=login_failed 的事件数；不保存密码/凭据。',
      tone: s.loginFailedCount > 0 ? 'danger' : 'default',
      note: '',
    },
    {
      key: 'rateLimited',
      label: '限流触发',
      value: formatNumber(s.rateLimitedCount),
      hint: 'event_type=rate_limited 的事件数；由限流中间件记录。',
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

/* ---- SSR 路由事件 ---- */
const seoRouteStats = computed(() => {
  const e = data.value?.seoRouteEvents
  if (!e) return []
  return [
    { key: 'total', label: '事件总数', value: e.totalEvents },
    { key: 'redirect301', label: '301 重定向', value: e.redirect301Count },
    { key: 'notFound404', label: '404 未找到', value: e.notFound404Count },
    { key: 'gone410', label: '410 已下线', value: e.gone410Count },
  ]
})
const seoRouteRows = computed(
  () =>
    (data.value?.seoRouteEvents.recentEvents ?? []).map((e) => ({
      id: e.id,
      occurredAt: formatDateTimeInZone(e.occurredAt, timezone.value),
      path: e.path,
      status: e.status,
      redirectTo: e.redirectTo ?? '—',
      isBot: e.isBot,
    })) as Record<string, unknown>[],
)
const seoRouteColumns = [
  { key: 'occurredAt', label: '时间' },
  { key: 'path', label: '路径', mono: true },
  { key: 'status', label: '状态', align: 'center' as const },
  { key: 'redirectTo', label: '跳转目标', mono: true },
  { key: 'isBot', label: '机器人' },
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

/* ---- 账号与第三方登录（现有对象） ---- */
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
        :extra="data.hasData ? '' : '所选区间暂无匿名事件数据（Phase 3 独立表按各自保留期统计）'"
      />

      <div class="banner banner-info ops-scope-note" role="note">
        <div class="ops-scope-text">
          <strong>运维与安全数据源</strong>
          <span class="badge badge-pill badge-success">{{ data.sources.phase }}</span>：
          请求指标、安全事件、SSR 路由事件与操作审计来自 Phase 3 独立表，与匿名事件表分开统计、不混算。
          安全事件仅 Admin 可见，完整 IP 仅在保留期内展示，接口不缓存、不导出、不写入应用日志；空数据不伪造。
        </div>
        <div class="ops-source-badges">
          <span
            v-for="src in sourceBadges"
            :key="src.key"
            class="badge badge-pill"
            :class="src.ok ? 'badge-success' : 'badge-warning'"
          >
            {{ src.label }}{{ src.ok ? '已接入' : '未接入' }}
          </span>
        </div>
      </div>

      <section class="panel" aria-labelledby="ops-requests-title">
        <div class="panel-head">
          <div>
            <h2 id="ops-requests-title" class="panel-title">请求指标（WebApi + SSR）</h2>
            <p class="panel-hint">
              统计所选区间内 WebApi 中间件与 SSR 上报的请求；按小时桶聚合，趋势按站点时区
              {{ data.timezone }} 自然日汇总，/api/internal 内部上报不计入，不记录 query/IP/UA。
              4xx 不含 429（429 单独统计）；请求指标保留期
              {{ formatNumber(data.requestMetrics.retentionDays) }} 天。
            </p>
          </div>
        </div>
        <div class="kpi-grid">
          <KpiCard
            v-for="card in requestCards"
            :key="card.key"
            :label="card.label"
            :value="card.value"
            :hint="card.hint"
            :tone="card.tone"
            :note="card.note"
          />
        </div>
        <p v-if="data.requestMetrics.totalRequests === 0" class="panel-foot-hint">
          所选区间内暂无请求指标记录；请求总数为真实聚合结果（0），平均/最大耗时显示 —，不伪造。
        </p>
      </section>

      <ChartPanel
        title="请求趋势（请求数 / 4xx / 5xx / 429）"
        :hint="`按站点时区（${data.timezone}）自然日汇总；4xx 不含 429；/api/internal 内部上报不计入。无记录时不绘制伪造的 0 线。`"
        :loading="loading"
        :error="error"
        :empty="requestTrendEmpty"
        empty-title="暂无请求趋势"
        empty-text="所选区间内没有请求指标记录；不绘制伪造的 0 线。"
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
              <p class="panel-hint">
                按来源 + 规范化路由模板 + 方法聚合，请求数降序最多 10 条；路由模板参数统一为 {id}，未匹配路径归为 unmatched。
              </p>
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
              <p class="panel-hint">
                按单次最大耗时降序、平均耗时降序，最多 10 条；耗时为请求处理耗时（毫秒）。
              </p>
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
            <p class="panel-hint">
              统计所选区间内 login_failed 与 rate_limited 安全事件；仅 Admin 可见，接口不缓存、不导出、不写应用日志。
              完整 IP 仅在保留期内展示（保留期 {{ formatNumber(data.securityEvents.retentionDays) }} 天），过期由后台任务清理。
            </p>
          </div>
        </div>
        <div class="kpi-grid">
          <KpiCard
            v-for="card in securityCards"
            :key="card.key"
            :label="card.label"
            :value="card.value"
            :hint="card.hint"
            :tone="card.tone"
            :note="card.note"
          />
        </div>
        <p v-if="data.securityEvents.totalEvents === 0" class="panel-foot-hint">
          所选区间内暂无安全事件；计数 0 为真实聚合结果，Top IP 与最近事件表为空。
        </p>
      </section>

      <div class="analytics-grid two-cols">
        <section class="panel" aria-labelledby="ops-security-ips-title">
          <div class="panel-head">
            <div>
              <h2 id="ops-security-ips-title" class="panel-title">
                Top IP（完整 IP）
                <span class="badge badge-pill badge-brand">{{ formatNumber(data.securityEvents.topIps.length) }} 个</span>
              </h2>
              <p class="panel-hint">
                按事件数降序最多 10 个 IP；仅安全排查看完整 IP、不脱敏，接口为 AdminOnly 且不缓存、不导出、不写应用日志。
              </p>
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
              <p class="panel-hint">
                按发生时间倒序最多展示最近 20 条；时间按站点时区 {{ data.timezone }} 展示；不保存密码/凭据，说明为服务端记录的短文本。
              </p>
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
            class="panel-foot-hint"
          >
            共 {{ formatNumber(data.securityEvents.totalEvents) }} 条，仅展示最近
            {{ formatNumber(data.securityEvents.recentEvents.length) }} 条。
          </p>
        </section>
      </div>

      <section class="panel" aria-labelledby="ops-seo-routes-title">
        <div class="panel-head">
          <div>
            <h2 id="ops-seo-routes-title" class="panel-title">
              SSR 路由事件（301 / 404 / 410）
              <span class="badge badge-pill badge-brand">{{ formatNumber(data.seoRouteEvents.totalEvents) }} 条</span>
            </h2>
            <p class="panel-hint">
              统计所选区间内 SSR 上报的 301/404/410 路由事件；来自 SeoRouteEvents 独立表，只记录状态、路径与跳转目标，不含 query/IP/UA。
              保留期 {{ formatNumber(data.seoRouteEvents.retentionDays) }} 天；时间按站点时区
              {{ data.timezone }} 展示。
            </p>
          </div>
        </div>
        <div class="stat-grid seo-route-stats">
          <div v-for="item in seoRouteStats" :key="item.key" class="stat-item">
            <span class="stat-label">{{ item.label }}</span>
            <span class="stat-value">{{ formatNumber(item.value) }}</span>
          </div>
        </div>
        <DataTable
          :columns="seoRouteColumns"
          :rows="seoRouteRows"
          row-key="id"
          empty-text="所选区间暂无 SSR 路由事件"
          max-height="360px"
        />
        <p
          v-if="data.seoRouteEvents.totalEvents > data.seoRouteEvents.recentEvents.length"
          class="panel-foot-hint"
        >
          共 {{ formatNumber(data.seoRouteEvents.totalEvents) }} 条，仅展示最近
          {{ formatNumber(data.seoRouteEvents.recentEvents.length) }} 条。
        </p>
      </section>

      <section class="panel" aria-labelledby="ops-audit-title">
        <div class="panel-head">
          <div>
            <h2 id="ops-audit-title" class="panel-title">
              操作审计（最近日志）
              <span class="badge badge-pill badge-brand">{{ formatNumber(data.auditLogs.totalEvents) }} 条</span>
            </h2>
            <p class="panel-hint">
              统计所选区间内管理端成功写请求（POST/PUT/PATCH/DELETE）的操作审计；来自 AuditLogs 独立表，不记录请求体、query 或凭据。
              保留期 {{ formatNumber(data.auditLogs.retentionDays) }} 天；最近日志按发生时间倒序最多展示 20 条，时间按站点时区
              {{ data.timezone }} 展示。
            </p>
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
          class="panel-foot-hint"
        >
          共 {{ formatNumber(data.auditLogs.totalEvents) }} 条，仅展示最近
          {{ formatNumber(data.auditLogs.recentEvents.length) }} 条。
        </p>
      </section>

      <section class="panel" aria-labelledby="ops-pipeline-title">
        <div class="panel-head">
          <div>
            <h2 id="ops-pipeline-title" class="panel-title">采集管道健康（现有匿名事件表）</h2>
            <p class="panel-hint">
              只统计 AnalyticsEvents 匿名事件；HTTP 请求指标、安全事件、SSR 路由事件与操作审计来自上方 Phase 3 独立表，不混算。
              时间按站点时区 {{ data.timezone }} 展示。
            </p>
          </div>
        </div>
        <div class="kpi-grid">
          <KpiCard
            v-for="card in pipelineCards"
            :key="card.key"
            :label="card.label"
            :value="card.value"
            :hint="card.hint"
            :note="card.note"
          />
          <KpiCard
            label="机器人访问占比（page_view）"
            :value="botCard.value"
            :note="botCard.note"
            hint="区间内 page_view 的机器人占比；机器人事件保留但不进入用户指标；样本 <30 时显示 —。"
            tone="warning"
          />
        </div>
        <p v-if="!data.hasData" class="panel-foot-hint">
          所选区间没有事件记录；上方「事件总量」「最早/最近事件时间」仍按全表展示，机器人占比不伪造。
        </p>
      </section>

      <div class="analytics-grid two-cols">
        <section class="panel" aria-labelledby="ops-accounts-title">
          <div class="panel-head">
            <div>
              <h2 id="ops-accounts-title" class="panel-title">账号与作者（现有对象）</h2>
              <p class="panel-hint">
                来自 Users / Authors 现有字段，只有最近一次登录时间，没有登录历史趋势；作者与登录账号是两个对象。
              </p>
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
              <p class="panel-hint">
                来自 ExternalLogins；只保存登录证明（平台 + 第三方用户 Id + 最近登录时间），不保存第三方资料或 token。
              </p>
            </div>
          </div>
          <DataTable
            :columns="externalLoginColumns"
            :rows="externalLoginRows"
            empty-text="暂无第三方登录绑定"
          />
        </section>
      </div>

      <section class="panel" aria-labelledby="ops-visits-note-title">
        <div class="panel-head">
          <div>
            <h2 id="ops-visits-note-title" class="panel-title">访问明细与安全边界</h2>
            <p class="panel-hint">
              访问明细（最近访问）在「总览」页签展示最近 10 条且 IP 脱敏；完整明细接口 GET /api/admin/analytics/visits
              需 AdminOnly，不缓存、不导出、不写应用日志。本页安全事件中的完整 IP 同样仅在保留期内对 Admin 可见，
              接口不缓存、不导出、不写应用日志（裁定 A08）。
            </p>
          </div>
        </div>
        <p class="muted">
          当前不做实时在线人数、周报、作者自助数据、Giscus 评论数或 CWV RUM（均按裁定后置）；运维页不展示这些指标。
        </p>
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
.banner.ops-scope-note {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: var(--space-2) var(--space-4);
  flex-wrap: wrap;
  line-height: 1.7;
}
.ops-scope-text {
  flex: 1 1 420px;
  min-width: 0;
}
.ops-scope-text .badge {
  margin: 0 2px;
  vertical-align: middle;
}
.ops-source-badges {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  flex-wrap: wrap;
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
.panel-hint {
  margin: var(--space-1) 0 0;
  font: var(--text-caption);
  color: var(--text-subtle);
  line-height: 1.7;
}
.panel-foot-hint {
  margin: var(--space-3) 0 0;
  font: var(--text-caption);
  color: var(--text-subtle);
}
.seo-route-stats {
  margin-bottom: var(--space-3);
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
