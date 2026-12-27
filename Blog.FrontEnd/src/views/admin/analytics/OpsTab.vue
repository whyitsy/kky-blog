<script setup lang="ts">
import { computed } from 'vue'
import { getAnalyticsOps } from '@/api/analytics'
import { useAnalyticsContext } from '@/composables/analyticsContext'
import { useAnalyticsQuery } from '@/composables/useAnalyticsQuery'
import KpiCard from '@/components/admin/analytics/KpiCard.vue'
import DataTable from '@/components/admin/analytics/DataTable.vue'
import AnalyticsMetaLine from '@/components/admin/analytics/AnalyticsMetaLine.vue'
import {
  formatDateTimeInZone,
  formatNumber,
  formatPercent,
  sampleSufficient,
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
    getAnalyticsOps({ from: ctx.range.value.from, to: ctx.range.value.to, signal }),
  deps,
)

const timezone = computed(() => data.value?.timezone ?? 'Asia/Shanghai')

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
      hint: 'AnalyticsEvents 全表行数（含机器人、含所有时间；保留 730 天）。',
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
      hint: '原始事件与原始 IP 同周期保留（裁定 A08/A09：730 天）；过期由后台任务分批清理。',
      note: '',
    },
  ]
})

const phase3Items = computed(() => {
  const n = data.value?.notAvailable
  if (!n) return []
  return [
    {
      key: 'requestMetrics',
      title: 'RequestMetrics（请求指标）',
      desc: '4xx/5xx/429 趋势、慢请求；按路由模板/分钟或小时聚合，不含 IP/UA。',
      available: n.requestMetrics,
    },
    {
      key: 'securityEvents',
      title: 'SecurityEvents（安全事件）',
      desc: '登录失败、限流、异常 IP；只存枚举/短文本，不存凭据，仅 Admin 可见。',
      available: n.securityEvents,
    },
    {
      key: 'seoRouteEvents',
      title: 'SeoRouteEvents（SSR 失败/重定向）',
      desc: 'SSR 产生的 404/301/410 记录与异常路径；不含 query/IP/UA。',
      available: n.seoRouteEvents,
    },
    {
      key: 'auditLogs',
      title: 'AuditLogs（操作审计）',
      desc: '管理操作「谁改了什么」；与匿名统计分表，Phase 3 可选。',
      available: n.auditLogs,
    },
  ]
})

const phaseLabel = computed(() => data.value?.notAvailable.phase ?? 'Phase 3')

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
        :extra="data.hasData ? '' : '所选区间暂无事件数据'"
      />

      <section class="panel phase3-panel" aria-labelledby="ops-phase3-title">
        <div class="panel-head">
          <div>
            <h2 id="ops-phase3-title" class="panel-title">
              Phase 3 待接入
              <span class="badge badge-pill badge-warning">{{ phaseLabel }}</span>
            </h2>
            <p class="panel-hint">
              按裁定 B16/B17：安全/运维/审计数据源属于 Phase 3，当前不建 RequestMetrics / SecurityEvents /
              SeoRouteEvents / AuditLogs 表；以下仅占位，不展示伪造的 4xx、登录失败或限流数据。
            </p>
          </div>
        </div>
        <div class="phase3-grid">
          <article v-for="item in phase3Items" :key="item.key" class="phase3-item">
            <header class="phase3-item-head">
              <h3 class="phase3-title">{{ item.title }}</h3>
              <span class="badge badge-pill" :class="item.available ? 'badge-success' : 'badge-warning'">
                {{ item.available ? '已接入' : `待接入（${phaseLabel}）` }}
              </span>
            </header>
            <p class="phase3-desc">{{ item.desc }}</p>
            <p class="phase3-empty">
              {{ item.available ? '数据源已接入，可在此扩展图表。' : '尚无数据源；接入后在此展示，不会用估算值填充。' }}
            </p>
          </article>
        </div>
      </section>

      <section class="panel" aria-labelledby="ops-pipeline-title">
        <div class="panel-head">
          <div>
            <h2 id="ops-pipeline-title" class="panel-title">采集管道健康（现有匿名事件表）</h2>
            <p class="panel-hint">
              只统计 AnalyticsEvents 匿名事件；不包含 HTTP 状态码/登录失败（Phase 3 独立表）。时间按站点时区
              {{ data.timezone }} 展示。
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
              需 AdminOnly，不缓存、不导出、不写应用日志。完整 IP 仅安全场景在保留期内可见（裁定 A08）。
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
.phase3-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 240px), 1fr));
  gap: var(--space-3);
}
.phase3-item {
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  padding: var(--space-3);
  border: 1px dashed var(--border-default);
  border-radius: var(--radius-md);
  background: color-mix(in srgb, var(--bg-raised) 40%, transparent);
}
.phase3-item-head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: var(--space-2);
  flex-wrap: wrap;
}
.phase3-title {
  margin: 0;
  font: var(--text-body-sm);
  font-weight: 700;
  color: var(--text-strong);
}
.phase3-desc {
  margin: 0;
  font: var(--text-caption);
  color: var(--text-muted);
  line-height: 1.7;
}
.phase3-empty {
  margin: 0;
  font: var(--text-caption);
  color: var(--text-subtle);
  line-height: 1.7;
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
