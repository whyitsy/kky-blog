<script setup lang="ts">
import { computed, ref } from 'vue'
import { RouterLink } from 'vue-router'
import { getAnalyticsSeo } from '@/api/analytics'
import { backfillSlugs } from '@/api/seo'
import { useAnalyticsContext } from '@/composables/analyticsContext'
import { useAnalyticsQuery } from '@/composables/useAnalyticsQuery'
import KpiCard from '@/components/admin/analytics/KpiCard.vue'
import DataTable from '@/components/admin/analytics/DataTable.vue'
import AnalyticsMetaLine from '@/components/admin/analytics/AnalyticsMetaLine.vue'
import { formatDateTimeInZone, formatNumber } from '@/utils/analyticsFormat'
import type { SlugBackfillResultDto } from '@/types'

const ctx = useAnalyticsContext()

const {
  data,
  loading,
  error,
  lastUpdated,
  reload,
} = useAnalyticsQuery(
  (signal) => getAnalyticsSeo(signal),
  [() => ctx.refreshKey.value],
)

const localZone = (() => {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC'
  } catch {
    return 'UTC'
  }
})()

const generatedText = computed(() =>
  data.value ? formatDateTimeInZone(data.value.generatedAt, localZone) : '',
)
const lastModifiedText = computed(() =>
  data.value?.sitemap.lastModified
    ? formatDateTimeInZone(data.value.sitemap.lastModified, localZone)
    : '—',
)

function fmtDate(iso: string | null): string {
  return formatDateTimeInZone(iso, localZone)
}

const seoKpis = computed(() => {
  const p = data.value?.posts
  const t = data.value?.taxonomies
  if (!p || !t) return []
  const tone = (count: number): 'warning' | 'success' => (count > 0 ? 'warning' : 'success')
  return [
    {
      key: 'posts',
      label: '已发布文章',
      value: formatNumber(p.publishedCount),
      note: `占位 slug 待回填 ${formatNumber(p.fallbackSlugCount)} 篇`,
      hint: '共统计已发布且未软删的文章（草稿不计）；占位 slug 指仍为自动生成形态（post-xxxx）的 URL。可在本页「存量 slug 回填」用 DeepSeek 回填，回填后旧占位 URL 不保留（无 SlugHistory）。',
      tone: tone(p.fallbackSlugCount),
    },
    {
      key: 'categories',
      label: '分类',
      value: formatNumber(t.categoryCount),
      note: `占位 slug 待回填 ${formatNumber(t.categoriesFallbackSlug)} 个`,
      hint: '分类总数为当前未软删分类数；占位 slug 指仍为 category-xxxx 自动生成形态的分类。可在本页「存量 slug 回填」用 DeepSeek 回填。',
      tone: tone(t.categoriesFallbackSlug),
    },
    {
      key: 'tags',
      label: '标签',
      value: formatNumber(t.tagCount),
      note: `占位 slug 待回填 ${formatNumber(t.tagsFallbackSlug)} 个`,
      hint: '标签总数为当前未软删标签数；占位 slug 指仍为 tag-xxxx 自动生成形态的标签。可在本页「存量 slug 回填」用 DeepSeek 回填。',
      tone: tone(t.tagsFallbackSlug),
    },
    {
      key: 'collections',
      label: '专栏',
      value: formatNumber(t.collectionCount),
      note: `缺 slug ${formatNumber(t.collectionsMissingSlug)} 个`,
      hint: '专栏没有自动 fallback，按 slug 缺失检查（数据库 NOT NULL，正常应为 0）。',
      tone: tone(t.collectionsMissingSlug),
    },
  ]
})

const missingSections = computed(() => {
  const p = data.value?.posts
  if (!p) return []
  return [
    {
      key: 'slug',
      title: '仍为占位 slug 的文章',
      count: p.fallbackSlugCount,
      rows: p.fallbackSlug,
      hint: '这些文章的 URL 仍是迁移/自动生成的占位形态（post-xxxxxxxxxxxx）。可在本页「存量 slug 回填」中用 DeepSeek 回填为语义化 slug；回填后旧占位 URL 不保留（无 SlugHistory）。',
      emptyText: '没有占位 slug，全部已回填',
    },
  ]
})

function issueRows(rows: { id: string; title: string; slug: string; publishedAt: string | null }[]) {
  return rows.map((row) => ({
    id: row.id,
    title: row.title,
    slug: row.slug || '—',
    publishedAt: fmtDate(row.publishedAt),
  })) as Record<string, unknown>[]
}
const issueColumns = [
  { key: 'title', label: '文章' },
  { key: 'slug', label: 'slug' },
  { key: 'publishedAt', label: '发布时间（本地时区）' },
]

const siteStatuses = computed(() => {
  const s = data.value?.site
  if (!s) return []
  return [
    { key: 'description', label: '站点描述', configured: s.siteDescriptionConfigured },
    { key: 'og', label: '站点默认 OG 图', configured: s.defaultOgImageConfigured },
  ]
})

const taxonomyIssueRows = computed(() => {
  const t = data.value?.taxonomies
  if (!t) return []
  const list: { kind: string; name: string; slug: string; issue: string }[] = []
  for (const item of t.categoriesFallbackSlugList) {
    list.push({ kind: '分类', name: item.name, slug: item.slug || '—', issue: '占位 slug' })
  }
  for (const item of t.tagsFallbackSlugList) {
    list.push({ kind: '标签', name: item.name, slug: item.slug || '—', issue: '占位 slug' })
  }
  for (const item of t.collectionsMissingSlugList) {
    list.push({ kind: '专栏', name: item.name, slug: item.slug || '—', issue: '缺 slug' })
  }
  return list as unknown as Record<string, unknown>[]
})
const taxonomyColumns = [
  { key: 'kind', label: '类型' },
  { key: 'name', label: '名称' },
  { key: 'slug', label: '当前 slug' },
  { key: 'issue', label: '问题' },
]
const taxonomyIssueCount = computed(() => {
  const t = data.value?.taxonomies
  if (!t) return 0
  return t.categoriesFallbackSlug + t.tagsFallbackSlug + t.collectionsMissingSlug
})
const listLimit = computed(() => data.value?.listLimit ?? 50)
const sitemapParts = computed(() => {
  const s = data.value?.sitemap
  if (!s) return []
  return [
    { label: '静态页', value: s.staticPageCount },
    { label: '专栏', value: s.collectionUrlCount },
    { label: '分类', value: s.categoryUrlCount },
    { label: '标签', value: s.tagUrlCount },
    { label: '文章', value: s.postUrlCount },
  ]
})

const seoRouteEvents = computed(() => data.value?.seoRouteEvents)
const seoRouteStats = computed(() => {
  const e = seoRouteEvents.value
  if (!e) return []
  return [
    { label: '301 重定向', value: e.redirect301Count },
    { label: '404 未找到', value: e.notFound404Count },
    { label: '410 已下线', value: e.gone410Count },
    { label: '事件总数', value: e.totalEvents },
  ]
})
const seoRouteRows = computed(
  () =>
    (seoRouteEvents.value?.recentEvents ?? []).map((e) => ({
      id: e.id,
      occurredAt: fmtDate(e.occurredAt),
      path: e.path,
      status: e.status,
      redirectTo: e.redirectTo ?? '—',
      isBot: e.isBot,
    })) as Record<string, unknown>[],
)
const seoRouteColumns = [
  { key: 'occurredAt', label: '时间（本地时区）' },
  { key: 'path', label: '路径', mono: true },
  { key: 'status', label: '状态', align: 'center' as const },
  { key: 'redirectTo', label: '跳转目标', mono: true },
  { key: 'isBot', label: '机器人' },
]

// ---------- 存量 slug 回填（AdminOnly，可能较慢） ----------
const backfillBusy = ref(false)
const backfillMsg = ref('')
const backfillError = ref('')
const backfillResult = ref<SlugBackfillResultDto | null>(null)

async function runBackfill() {
  if (backfillBusy.value) return
  if (
    !window.confirm(
      '将用 DeepSeek 为仍是占位形态（post-xxx / category-xxx / tag-xxx）的存量 slug 生成可读短英文，可能耗时较久；人工设置过的 slug 不会被改动。继续？',
    )
  ) {
    return
  }

  backfillBusy.value = true
  backfillMsg.value = ''
  backfillError.value = ''
  backfillResult.value = null
  try {
    const res = await backfillSlugs()
    backfillResult.value = res
    backfillMsg.value =
      res.totalUpdated > 0
        ? `已更新 ${res.totalUpdated} 条（文章 ${res.postsUpdated} / 分类 ${res.categoriesUpdated} / 标签 ${res.tagsUpdated}）；剩余 ${res.totalRemaining} 条（文章 ${res.postsRemaining} / 分类 ${res.categoriesRemaining} / 标签 ${res.tagsRemaining}）`
        : `本次没有需要回填的占位 slug；剩余 ${res.totalRemaining} 条`
    // 回填后重新拉取统计，让文章/分类/标签卡片与下方占位明细同步刷新
    reload()
  } catch (e) {
    backfillError.value = e instanceof Error ? e.message : '回填失败'
  } finally {
    backfillBusy.value = false
  }
}
</script>

<template>
  <div class="analytics-tab">
    <div v-if="error && !data" class="banner banner-error" role="alert">
      <span>{{ error }}</span>
      <button type="button" class="btn btn-ghost btn-sm" @click="reload">重试</button>
    </div>

    <div v-else-if="loading && !data" class="skeleton-wrap" aria-hidden="true">
      <div class="skeleton-kpi-row">
        <span v-for="n in 4" :key="n" class="skeleton-kpi shimmer" />
      </div>
      <span class="skeleton-block shimmer" />
    </div>

    <template v-else-if="data">
      <div v-if="error" class="banner banner-error" role="alert">
        <span>{{ error }}</span>
        <button type="button" class="btn btn-ghost btn-sm" @click="reload">重试</button>
      </div>

      <div class="banner banner-info seo-scope-note" role="note">
        <strong>站内 SEO 数据</strong>：只统计本站文章占位 slug、分类/标签/专栏 slug、站点 SEO 配置状态、sitemap/robots 状态与 SSR 路由事件（301/404/410）。
        按裁定 B14，<strong>未接入 Search Console / Bing / 百度的自动数据</strong>，本页不展示展示量、点击、CTR 或排名，也没有 GSC 图表。
      </div>

      <div class="seo-meta-row">
        <AnalyticsMetaLine
          :updated-at="lastUpdated"
          :show-data-since="false"
          :extra="`数据生成时间 ${generatedText}（浏览器本地时区）`"
        />
        <button type="button" class="btn btn-ghost btn-sm" :disabled="loading" @click="reload">
          {{ loading ? '刷新中…' : '刷新' }}
        </button>
      </div>

      <section class="panel" aria-labelledby="seo-site-title">
        <div class="panel-head">
          <div>
            <h2 id="seo-site-title" class="panel-title">站点 SEO 配置</h2>
            <p class="panel-hint">
              站点名称「{{ data.site.siteName }}」；只返回是否已配置。
              <RouterLink class="link" to="/admin/site">去「网站配置」完善站点描述/默认 OG 图</RouterLink>
            </p>
          </div>
        </div>
        <div class="status-grid">
          <div v-for="item in siteStatuses" :key="item.key" class="status-item">
            <span class="status-label">{{ item.label }}</span>
            <span class="badge badge-pill" :class="item.configured ? 'badge-success' : 'badge-warning'">
              {{ item.configured ? '已配置' : '未配置' }}
            </span>
          </div>
        </div>

        <div class="seo-subhead">
          <h3 class="seo-subtitle">内容与 slug 概览</h3>
          <p class="panel-hint">
            文章 / 分类 / 标签 / 专栏合计数量与占位（或缺失）slug 合并展示；占位明细与回填入口在下方。
          </p>
        </div>
        <div class="kpi-grid seo-kpi-grid">
          <KpiCard
            v-for="card in seoKpis"
            :key="card.key"
            :label="card.label"
            :value="card.value"
            :note="card.note"
            :hint="card.hint"
            :tone="card.tone"
          />
        </div>

        <div class="seo-backfill">
          <div class="seo-backfill-head">
            <h3 class="seo-subtitle">存量 slug 回填</h3>
            <p class="panel-hint">
              用 DeepSeek 替换仍是占位形态（post-xxx / category-xxx / tag-xxx）的存量 slug；
              人工设置过的 slug 不会被改动。可能耗时较久，可重复执行直到剩余为 0。
            </p>
          </div>
          <p v-if="backfillMsg" class="banner banner-success">{{ backfillMsg }}</p>
          <p v-if="backfillError" class="banner banner-error">{{ backfillError }}</p>
          <p v-if="backfillResult && backfillResult.totalRemaining > 0" class="panel-hint">
            还有剩余项，可再次点击继续回填（本次每类最多处理 {{ backfillResult.limit }} 条）。
          </p>
          <div class="seo-backfill-actions">
            <button type="button" class="btn btn-ghost" :disabled="backfillBusy" @click="runBackfill">
              {{ backfillBusy ? '回填中...（可能较慢）' : '回填存量 slug' }}
            </button>
          </div>
        </div>
      </section>

      <div class="analytics-grid two-cols">
        <section class="panel" aria-labelledby="seo-links-title">
          <div class="panel-head">
            <div>
              <h2 id="seo-links-title" class="panel-title">sitemap / robots</h2>
              <p class="panel-hint">
                公开端点为匿名访问、由 WebApi 动态生成；规范域名
                {{ data.links.siteBaseUrl || '未配置（显示站内路径）' }}。
              </p>
            </div>
          </div>
          <ul class="link-list">
            <li>
              <span class="link-label">sitemap</span>
              <a class="link mono" :href="data.links.sitemap" target="_blank" rel="noopener noreferrer">{{ data.links.sitemap }}</a>
            </li>
            <li>
              <span class="link-label">robots</span>
              <a class="link mono" :href="data.links.robots" target="_blank" rel="noopener noreferrer">{{ data.links.robots }}</a>
            </li>
          </ul>
          <p class="panel-hint">
            sitemap 只含规范 slug 地址与公开内容，不含旧 GUID/草稿/软删/后台路径；缓存 10 分钟并在内容变更时主动失效，不宣称发布后即时可见。
          </p>
        </section>

        <section class="panel" aria-labelledby="seo-sitemap-title">
          <div class="panel-head">
            <div>
              <h2 id="seo-sitemap-title" class="panel-title">
                sitemap URL 数
                <span class="badge badge-pill badge-brand">{{ formatNumber(data.sitemap.urlCount) }}</span>
              </h2>
              <p class="panel-hint">
                与公开 /sitemap.xml 同一公开规则统计（站内数据）；最后内容修改时间 {{ lastModifiedText }}（浏览器本地时区）。
              </p>
            </div>
          </div>
          <div class="parts-grid">
            <div v-for="part in sitemapParts" :key="part.label" class="part-item">
              <span class="part-label">{{ part.label }}</span>
              <span class="part-value">{{ formatNumber(part.value) }}</span>
            </div>
          </div>
        </section>
      </div>

      <section class="panel" aria-labelledby="seo-route-events-title">
        <div class="panel-head">
          <div>
            <h2 id="seo-route-events-title" class="panel-title">
              SSR 路由事件（301 / 404 / 410）
              <span class="badge badge-pill badge-brand">
                {{ formatNumber(data.seoRouteEvents.totalEvents) }} 条
              </span>
            </h2>
            <p class="panel-hint">
              来自 SeoRouteEvents 独立表（SSR 上报）；只记录状态、路径与跳转目标，不含 query/IP/UA；保留期
              {{ formatNumber(data.seoRouteEvents.retentionDays) }} 天。计数为保留期内全量，最近事件按发生时间倒序展示最近
              {{ data.seoRouteEvents.recentEvents.length }} 条，时间按浏览器本地时区（{{ localZone }}）展示。
            </p>
          </div>
        </div>
        <div class="parts-grid seo-route-stats">
          <div v-for="part in seoRouteStats" :key="part.label" class="part-item">
            <span class="part-label">{{ part.label }}</span>
            <span class="part-value">{{ formatNumber(part.value) }}</span>
          </div>
        </div>
        <DataTable
          :columns="seoRouteColumns"
          :rows="seoRouteRows"
          row-key="id"
          empty-text="保留期内暂无 301 / 404 / 410 路由事件"
          max-height="360px"
        />
      </section>

      <div class="analytics-grid">
        <section
          v-for="section in missingSections"
          :key="section.key"
          class="panel"
          :aria-labelledby="`seo-missing-${section.key}-title`"
        >
          <div class="panel-head">
            <div>
              <h2 :id="`seo-missing-${section.key}-title`" class="panel-title">
                {{ section.title }}
                <span class="badge badge-pill" :class="section.count > 0 ? 'badge-warning' : 'badge-success'">
                  {{ formatNumber(section.count) }} 篇
                </span>
              </h2>
              <p class="panel-hint">{{ section.hint }}</p>
            </div>
          </div>
          <DataTable
            :columns="issueColumns"
            :rows="issueRows(section.rows)"
            :empty-text="section.count === 0 ? section.emptyText : '仅展示前 ' + listLimit + ' 条'"
            max-height="320px"
          >
            <template #cell-title="{ row }">
              <RouterLink class="link" :to="`/admin/posts/${row.id}/edit`" :title="String(row.title)">
                {{ row.title }}
              </RouterLink>
            </template>
          </DataTable>
          <p v-if="section.count > section.rows.length" class="panel-foot-hint">
            共 {{ formatNumber(section.count) }} 篇，仅展示前 {{ section.rows.length }} 篇；完整数据可在文章管理逐篇查看。
          </p>
        </section>
      </div>

      <section v-if="taxonomyIssueCount > 0" class="panel" aria-labelledby="seo-taxonomy-title">
        <div class="panel-head">
          <div>
            <h2 id="seo-taxonomy-title" class="panel-title">
              分类 / 标签占位 slug · 专栏缺 slug 明细
              <span class="badge badge-pill badge-warning">
                待处理 {{ taxonomyIssueCount }} 个
              </span>
            </h2>
            <p class="panel-hint">
              分类/标签的 slug 仍为迁移/自动生成的占位形态（category-/tag- 开头 + 12 位 hex）时，可在本页「存量 slug 回填」中用 DeepSeek 回填；回填后旧占位 URL 不保留（无 SlugHistory）。专栏没有自动 fallback，仍按 slug 缺失检查（数据库 NOT NULL，正常应为 0）。
            </p>
          </div>
        </div>
        <DataTable
          :columns="taxonomyColumns"
          :rows="taxonomyIssueRows"
          caption="占位 slug / 缺 slug 明细"
          empty-text="没有占位 slug 或缺失"
        />
      </section>

      <p class="analytics-note">
        说明：本页只读站内 slug 统计、站点 SEO 配置状态、公开 sitemap 统计与 SSR 路由事件；GSC/Bing/百度站长平台的展示、点击、CTR、排名与索引覆盖属于外部数据，按裁定不接入，也不使用假数据替代。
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
  margin: var(--space-2) 0 0;
  font: var(--text-caption);
  color: var(--text-subtle);
}
.seo-scope-note {
  line-height: 1.7;
}
.seo-meta-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-3);
  flex-wrap: wrap;
}
.status-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(170px, 1fr));
  gap: var(--space-3);
}
.status-item {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-2);
  padding: var(--space-2) var(--space-3);
  border: 1px solid var(--border-subtle);
  border-radius: var(--radius-sm);
  background: color-mix(in srgb, var(--bg-raised) 50%, transparent);
}
.status-label {
  font: var(--text-caption);
  color: var(--text-muted);
}
.seo-subhead {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
  margin-top: var(--space-4);
}
.seo-subtitle {
  margin: 0;
  font: var(--text-body);
  font-weight: 700;
  color: var(--text-strong);
}
.seo-kpi-grid {
  margin-top: var(--space-3);
}
.seo-backfill {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  margin-top: var(--space-4);
  padding-top: var(--space-4);
  border-top: 1px dashed var(--border-subtle);
}
.seo-backfill-head {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
}
.seo-backfill-actions {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  flex-wrap: wrap;
}
.link-list {
  list-style: none;
  margin: 0;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
}
.link-list li {
  display: flex;
  align-items: baseline;
  gap: var(--space-3);
  flex-wrap: wrap;
}
.link-label {
  min-width: 56px;
  font: var(--text-caption);
  color: var(--text-subtle);
}
.link-list .link {
  white-space: normal;
  overflow-wrap: anywhere;
}
.parts-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(90px, 1fr));
  gap: var(--space-2);
}
.seo-route-stats {
  margin-bottom: var(--space-3);
}
.part-item {
  display: flex;
  flex-direction: column;
  gap: 2px;
  padding: var(--space-2) var(--space-3);
  border: 1px solid var(--border-subtle);
  border-radius: var(--radius-sm);
  background: color-mix(in srgb, var(--bg-raised) 50%, transparent);
}
.part-label {
  font: var(--text-caption);
  color: var(--text-muted);
}
.part-value {
  font: var(--text-body-sm);
  font-weight: 700;
  color: var(--text-strong);
  font-variant-numeric: tabular-nums;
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
