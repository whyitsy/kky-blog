<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'
import { getAnalyticsContent } from '@/api/analytics'
import { useAnalyticsContext } from '@/composables/analyticsContext'
import { useAnalyticsQuery } from '@/composables/useAnalyticsQuery'
import KpiCard from '@/components/admin/analytics/KpiCard.vue'
import ChartPanel from '@/components/admin/analytics/ChartPanel.vue'
import DataTable from '@/components/admin/analytics/DataTable.vue'
import AnalyticsMetaLine from '@/components/admin/analytics/AnalyticsMetaLine.vue'
import LineTrendChart from '@/components/admin/charts/LineTrendChart.vue'
import RankBarChart from '@/components/admin/charts/RankBarChart.vue'
import {
  formatDateInZone,
  formatDateTimeInZone,
  formatNumber,
  topNAndOther,
} from '@/utils/analyticsFormat'

const ctx = useAnalyticsContext()
const route = useRoute()
const router = useRouter()

const STALE_OPTIONS = [6, 12, 24, 36] as const

/** 陈旧阈值（月）与 URL query 同步；默认 12 个月不写进 URL */
const staleMonths = computed<number>(() => {
  const raw = typeof route.query.staleMonths === 'string' ? Number(route.query.staleMonths) : 12
  return (STALE_OPTIONS as readonly number[]).includes(raw) ? raw : 12
})

function onStaleChange(event: Event): void {
  const value = Number((event.target as HTMLSelectElement).value)
  const next = { ...route.query } as Record<string, string | undefined>
  if (value === 12) delete next.staleMonths
  else next.staleMonths = String(value)
  void router.replace({ query: next })
}

const deps = [
  () => ctx.range.value.from,
  () => ctx.range.value.to,
  () => staleMonths.value,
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
    getAnalyticsContent({
      from: ctx.range.value.from,
      to: ctx.range.value.to,
      staleMonths: staleMonths.value,
      signal,
    }),
  deps,
)

const timezone = computed(() => data.value?.timezone ?? 'Asia/Shanghai')

const primaryKpis = computed(() => {
  const s = data.value?.stock
  if (!s) return []
  return [
    {
      key: 'published',
      label: '已发布文章',
      value: formatNumber(s.publishedCount),
    },
    {
      key: 'drafts',
      label: '草稿',
      value: formatNumber(s.draftCount),
    },
    {
      key: 'words',
      label: '总字数（已发布）',
      value: formatNumber(s.totalWordCount),
    },
    {
      key: 'avg',
      label: '均字数（已发布）',
      value: formatNumber(s.averageWordCount),
    },
    {
      key: 'views',
      label: '历史累计浏览',
      value: formatNumber(s.historicalViewTotal),
    },
    {
      key: 'days',
      label: '建站天数',
      value: formatNumber(s.siteDays),
    },
    {
      key: 'rangePublished',
      label: '所选区间发布',
      value: formatNumber(s.publishedInRange),
    },
  ]
})

const objectStats = computed(() => {
  const s = data.value?.stock
  if (!s) return []
  return [
    { label: '分类', value: s.categoryCount },
    { label: '标签', value: s.tagCount },
    { label: '专栏', value: s.collectionCount },
    { label: '作者', value: s.authorCount },
    { label: '账号', value: s.userCount },
    { label: '启用账号', value: s.activeUserCount },
    { label: '管理员账号', value: s.adminUserCount },
    { label: '作者账号', value: s.authorUserCount },
  ]
})

/* ---- 发布节奏 ---- */
const monthly = computed(() => data.value?.monthlyPublishing ?? [])
const monthlyLabels = computed(() => monthly.value.map((m) => m.month))
const monthlyItems = computed(() =>
  monthly.value.map((m) => ({ name: m.month, value: m.publishedCount })),
)
const cumulativeValues = computed(() => {
  let sum = 0
  return monthly.value.map((m) => {
    sum += m.publishedCount
    return sum
  })
})
const monthlyTotal = computed(() => cumulativeValues.value.at(-1) ?? 0)
const monthlyEmpty = computed(() => !data.value || monthlyTotal.value === 0)
const monthlyTableRows = computed(
  () =>
    monthly.value.map((m, index) => ({
      month: m.month,
      published: m.publishedCount,
      cumulative: cumulativeValues.value[index] ?? 0,
    })) as Record<string, unknown>[],
)
const monthlyColumns = [
  { key: 'month', label: '月份' },
  { key: 'published', label: '当月发布', align: 'right' as const },
  { key: 'cumulative', label: '窗口内累计', align: 'right' as const },
]

/* ---- 分布 ---- */
const categoryItems = computed(() =>
  topNAndOther(
    (data.value?.categories ?? []).map((c) => ({ name: c.name, value: c.publishedPostCount })),
    10,
  ),
)
const tagItems = computed(() =>
  topNAndOther(
    (data.value?.tags ?? []).map((t) => ({ name: t.name, value: t.publishedPostCount })),
    10,
  ),
)
const collectionItems = computed(() =>
  topNAndOther(
    (data.value?.collections ?? []).map((c) => ({ name: c.title, value: c.publishedPostCount })),
    10,
  ),
)
const categoryRows = computed(
  () =>
    (data.value?.categories ?? []).map((c) => ({
      name: c.name,
      slug: c.slug,
      publishedPostCount: c.publishedPostCount,
    })) as Record<string, unknown>[],
)
const tagRows = computed(
  () =>
    (data.value?.tags ?? []).map((t) => ({
      name: t.name,
      slug: t.slug,
      publishedPostCount: t.publishedPostCount,
      used: t.publishedPostCount > 0,
    })) as Record<string, unknown>[],
)
const collectionRows = computed(
  () =>
    (data.value?.collections ?? []).map((c) => ({
      title: c.title,
      slug: c.slug,
      isPublished: c.isPublished,
      publishedPostCount: c.publishedPostCount,
      draftPostCount: c.draftPostCount,
      lastPostAt: formatDateTimeInZone(c.lastPostAt, timezone.value),
    })) as Record<string, unknown>[],
)
const taxonomyColumns = [
  { key: 'name', label: '名称' },
  { key: 'publishedPostCount', label: '已发布文章数', align: 'right' as const },
]
const tagColumns = [
  { key: 'name', label: '标签' },
  { key: 'publishedPostCount', label: '已发布文章数', align: 'right' as const },
  { key: 'used', label: '使用状态' },
]
const collectionColumns = [
  { key: 'title', label: '专栏' },
  { key: 'isPublished', label: '公开状态' },
  { key: 'publishedPostCount', label: '已发布', align: 'right' as const },
  { key: 'draftPostCount', label: '草稿', align: 'right' as const },
  { key: 'lastPostAt', label: '最后文章时间' },
]

/* ---- Top 文章 ---- */
const topItems = computed(() =>
  (data.value?.topPosts ?? []).map((p) => ({ name: p.title, value: p.historicalViewCount })),
)
const topEmpty = computed(() => !data.value || data.value.topPosts.length === 0)
const topRows = computed(
  () =>
    (data.value?.topPosts ?? []).map((p) => ({
      id: p.id,
      title: p.title,
      categoryName: p.categoryName,
      tags: p.tags.join('、'),
      historicalViewCount: p.historicalViewCount,
      wordCount: p.wordCount,
      publishedAt: formatDateInZone(p.publishedAt, timezone.value),
    })) as Record<string, unknown>[],
)
const topColumns = [
  { key: 'title', label: '文章' },
  { key: 'categoryName', label: '分类' },
  { key: 'tags', label: '标签' },
  { key: 'historicalViewCount', label: '历史累计浏览', align: 'right' as const },
  { key: 'wordCount', label: '字数', align: 'right' as const },
  { key: 'publishedAt', label: '发布时间' },
]

/* ---- 异常/待关注内容 ---- */
const zeroRows = computed(
  () =>
    (data.value?.zeroViewPosts ?? []).map((p) => ({
      id: p.id,
      title: p.title,
      categoryName: p.categoryName,
      wordCount: p.wordCount,
      publishedAt: formatDateInZone(p.publishedAt, timezone.value),
    })) as Record<string, unknown>[],
)
const zeroColumns = [
  { key: 'title', label: '文章' },
  { key: 'categoryName', label: '分类' },
  { key: 'wordCount', label: '字数', align: 'right' as const },
  { key: 'publishedAt', label: '发布时间' },
]

const staleRows = computed(
  () =>
    (data.value?.stalePosts ?? []).map((p) => ({
      id: p.id,
      title: p.title,
      categoryName: p.categoryName,
      lastActivityAt: formatDateTimeInZone(p.lastActivityAt, timezone.value),
      daysSinceUpdate: p.daysSinceUpdate,
      historicalViewCount: p.historicalViewCount,
    })) as Record<string, unknown>[],
)
const staleColumns = [
  { key: 'title', label: '文章' },
  { key: 'categoryName', label: '分类' },
  { key: 'lastActivityAt', label: '最后活动时间' },
  { key: 'daysSinceUpdate', label: '距今（天）', align: 'right' as const },
  { key: 'historicalViewCount', label: '历史累计浏览', align: 'right' as const },
]

const draftRows = computed(
  () =>
    (data.value?.drafts ?? []).map((d) => ({
      id: d.id,
      title: d.title,
      createdAt: formatDateTimeInZone(d.createdAt, timezone.value),
      updatedAt: formatDateTimeInZone(d.updatedAt, timezone.value),
      ageDays: d.ageDays,
      wordCount: d.wordCount,
    })) as Record<string, unknown>[],
)
const draftColumns = [
  { key: 'title', label: '草稿' },
  { key: 'createdAt', label: '创建时间' },
  { key: 'updatedAt', label: '最后修改' },
  { key: 'ageDays', label: '草稿天数', align: 'right' as const },
  { key: 'wordCount', label: '字数', align: 'right' as const },
]

const authorRows = computed(
  () =>
    (data.value?.authors ?? []).map((a) => ({
      name: a.name,
      publishedCount: a.publishedCount,
      draftCount: a.draftCount,
      totalWordCount: a.totalWordCount,
      lastPublishedAt: formatDateInZone(a.lastPublishedAt, timezone.value),
    })) as Record<string, unknown>[],
)
const authorColumns = [
  { key: 'name', label: '作者' },
  { key: 'publishedCount', label: '已发布', align: 'right' as const },
  { key: 'draftCount', label: '草稿', align: 'right' as const },
  { key: 'totalWordCount', label: '已发布字数', align: 'right' as const },
  { key: 'lastPublishedAt', label: '最近发布' },
]

</script>

<template>
  <div class="analytics-tab">
    <div v-if="error && !data" class="banner banner-error" role="alert">
      <span>{{ error }}</span>
      <button type="button" class="btn btn-ghost btn-sm" @click="reload">重试</button>
    </div>

    <div v-else-if="loading && !data" class="content-skeleton" aria-hidden="true">
      <div class="skeleton-kpi-row">
        <span v-for="n in 7" :key="n" class="skeleton-kpi shimmer" />
      </div>
      <span class="skeleton-block shimmer" />
      <span class="skeleton-block shimmer" />
    </div>

    <template v-else-if="data">
      <div v-if="error" class="banner banner-error" role="alert">
        <span>{{ error }}</span>
        <button type="button" class="btn btn-ghost btn-sm" @click="reload">重试</button>
      </div>

      <AnalyticsMetaLine
        :timezone="data.timezone"
        :show-data-since="false"
        :updated-at="lastUpdated"
      />

      <div class="kpi-grid">
        <KpiCard
          v-for="card in primaryKpis"
          :key="card.key"
          :label="card.label"
          :value="card.value"
          :tone="card.key === 'views' ? 'warning' : 'default'"
        />
      </div>

      <section class="panel objects-panel" aria-labelledby="content-objects-title">
        <div class="panel-head">
          <div>
            <h2 id="content-objects-title" class="panel-title">内容对象数量</h2>
          </div>
        </div>
        <div class="object-grid">
          <div v-for="item in objectStats" :key="item.label" class="object-item">
            <span class="object-label">{{ item.label }}</span>
            <span class="object-value">{{ formatNumber(item.value) }}</span>
          </div>
        </div>
      </section>

      <div class="analytics-grid two-cols">
        <ChartPanel
          title="发布节奏（按月）"
          :loading="loading"
          :error="error"
          :empty="monthlyEmpty"
          empty-title="近 24 个月暂无发布"
          empty-text="暂无数据"
          :has-data="Boolean(data)"
          @retry="reload"
        >
          <RankBarChart :items="monthlyItems" :horizontal="false" unit="篇" :label-max="7" />
          <template #table>
            <DataTable :columns="monthlyColumns" :rows="monthlyTableRows" max-height="320px" />
          </template>
        </ChartPanel>

        <ChartPanel
          title="累计发布（近 24 个月窗口内）"
          :loading="loading"
          :error="error"
          :empty="monthlyEmpty"
          empty-title="近 24 个月暂无发布"
          empty-text="暂无数据"
          :has-data="Boolean(data)"
          @retry="reload"
        >
          <LineTrendChart
            :labels="monthlyLabels"
            :series="[{ key: 'cumulative', name: '窗口内累计发布', values: cumulativeValues }]"
            unit="篇"
          />
          <template #table>
            <DataTable :columns="monthlyColumns" :rows="monthlyTableRows" max-height="320px" />
          </template>
        </ChartPanel>
      </div>

      <div class="analytics-grid three-cols">
        <ChartPanel
          title="分类分布（已发布文章）"
          :loading="loading"
          :error="error"
          :empty="!data.categories.length"
          empty-title="还没有分类"
          empty-text="暂无数据"
          :has-data="Boolean(data)"
          @retry="reload"
        >
          <RankBarChart :items="categoryItems" unit="篇" />
          <template #table>
            <DataTable :columns="taxonomyColumns" :rows="categoryRows" />
          </template>
        </ChartPanel>

        <ChartPanel
          title="标签分布（已发布文章）"
          :loading="loading"
          :error="error"
          :empty="!data.tags.length"
          empty-title="还没有标签"
          empty-text="暂无数据"
          :has-data="Boolean(data)"
          @retry="reload"
        >
          <RankBarChart :items="tagItems" unit="篇" />
          <template #table>
            <DataTable :columns="tagColumns" :rows="tagRows">
              <template #cell-used="{ row }">
                <span class="badge badge-pill" :class="row.used ? 'badge-success' : 'badge-warning'">
                  {{ row.used ? '使用中' : '未使用' }}
                </span>
              </template>
            </DataTable>
          </template>
        </ChartPanel>

        <ChartPanel
          title="专栏分布（已发布文章）"
          :loading="loading"
          :error="error"
          :empty="!data.collections.length"
          empty-title="还没有专栏"
          empty-text="暂无数据"
          :has-data="Boolean(data)"
          @retry="reload"
        >
          <RankBarChart :items="collectionItems" unit="篇" />
          <template #table>
            <DataTable :columns="collectionColumns" :rows="collectionRows">
              <template #cell-isPublished="{ row }">
                <span class="badge badge-pill" :class="row.isPublished ? 'badge-success' : 'badge-warning'">
                  {{ row.isPublished ? '公开' : '隐藏' }}
                </span>
              </template>
            </DataTable>
          </template>
        </ChartPanel>
      </div>

      <ChartPanel
        title="Top 文章（历史累计浏览）"
        :loading="loading"
        :error="error"
        :empty="topEmpty"
        empty-title="暂无已发布文章"
        empty-text="暂无数据"
        :has-data="Boolean(data)"
        @retry="reload"
      >
        <RankBarChart :items="topItems" unit="次历史累计浏览" :label-max="18" />
        <template #table>
          <DataTable :columns="topColumns" :rows="topRows" max-height="360px">
            <template #cell-title="{ row }">
              <RouterLink class="link" :to="`/admin/posts/${row.id}/edit`" :title="String(row.title)">
                {{ row.title }}
              </RouterLink>
            </template>
          </DataTable>
        </template>
      </ChartPanel>

      <!-- 待关注内容 -->
      <section class="panel" aria-labelledby="zero-view-title">
        <div class="panel-head">
          <div>
            <h2 id="zero-view-title" class="panel-title">
              零浏览文章
              <span class="badge badge-pill badge-warning">{{ formatNumber(data.zeroViewCount) }} 篇</span>
            </h2>
          </div>
        </div>
        <DataTable
          :columns="zeroColumns"
          :rows="zeroRows"
          :empty-text="data.stock.publishedCount === 0 ? '还没有已发布文章' : '没有零浏览的已发布文章'"
          max-height="360px"
        >
          <template #cell-title="{ row }">
            <RouterLink class="link" :to="`/admin/posts/${row.id}/edit`" :title="String(row.title)">
              {{ row.title }}
            </RouterLink>
          </template>
        </DataTable>
        <p v-if="data.zeroViewCount > data.zeroViewPosts.length" class="panel-foot-hint">
          共 {{ formatNumber(data.zeroViewCount) }} 篇，仅展示前 {{ data.zeroViewPosts.length }} 篇。
        </p>
      </section>

      <section class="panel" aria-labelledby="stale-title">
        <div class="panel-head">
          <div>
            <h2 id="stale-title" class="panel-title">
              陈旧内容
              <span class="badge badge-pill badge-warning">{{ formatNumber(data.staleCount) }} 篇</span>
            </h2>
          </div>
          <label class="inline-field">
            <span class="date-label">陈旧阈值</span>
            <select class="select compact-select" :value="staleMonths" aria-label="陈旧内容判定月数" @change="onStaleChange">
              <option v-for="m in STALE_OPTIONS" :key="m" :value="m">{{ m }} 个月</option>
            </select>
          </label>
        </div>
        <DataTable
          :columns="staleColumns"
          :rows="staleRows"
          :empty-text="`没有超过 ${data.staleMonths} 个月未更新的已发布文章`"
          max-height="360px"
        >
          <template #cell-title="{ row }">
            <RouterLink class="link" :to="`/admin/posts/${row.id}/edit`" :title="String(row.title)">
              {{ row.title }}
            </RouterLink>
          </template>
        </DataTable>
        <p v-if="data.staleCount > data.stalePosts.length" class="panel-foot-hint">
          共 {{ formatNumber(data.staleCount) }} 篇，仅展示最久未更新的前 {{ data.stalePosts.length }} 篇。
        </p>
      </section>

      <section class="panel" aria-labelledby="draft-title">
        <div class="panel-head">
          <div>
            <h2 id="draft-title" class="panel-title">
              草稿年龄
              <span class="badge badge-pill badge-info">{{ formatNumber(data.stock.draftCount) }} 篇</span>
            </h2>
          </div>
        </div>
        <DataTable
          :columns="draftColumns"
          :rows="draftRows"
          :empty-text="data.stock.draftCount === 0 ? '没有草稿' : '暂无草稿数据'"
          max-height="360px"
        >
          <template #cell-title="{ row }">
            <RouterLink class="link" :to="`/admin/posts/${row.id}/edit`" :title="String(row.title)">
              {{ row.title }}
            </RouterLink>
          </template>
        </DataTable>
        <p v-if="data.stock.draftCount > data.drafts.length" class="panel-foot-hint">
          共 {{ formatNumber(data.stock.draftCount) }} 篇，仅展示最早的 {{ data.drafts.length }} 篇。
        </p>
      </section>

      <div class="analytics-grid two-cols">
        <section class="panel" aria-labelledby="unused-tags-title">
          <div class="panel-head">
            <div>
              <h2 id="unused-tags-title" class="panel-title">
                未使用标签
                <span class="badge badge-pill badge-warning">{{ formatNumber(data.unusedTags.length) }} 个</span>
              </h2>
            </div>
          </div>
          <div v-if="data.unusedTags.length" class="chip-list">
            <span v-for="tag in data.unusedTags" :key="tag.id" class="tag-badge" :title="tag.slug">
              {{ tag.name }}
            </span>
          </div>
          <p v-else class="muted">所有标签都已被已发布文章使用。</p>
        </section>

        <section class="panel" aria-labelledby="authors-title">
          <div class="panel-head">
            <div>
              <h2 id="authors-title" class="panel-title">作者贡献</h2>
            </div>
          </div>
          <DataTable :columns="authorColumns" :rows="authorRows" empty-text="还没有作者" max-height="320px" />
        </section>
      </div>

      <section class="panel" aria-labelledby="collections-table-title">
        <div class="panel-head">
          <div>
            <h2 id="collections-table-title" class="panel-title">专栏明细</h2>
          </div>
        </div>
        <DataTable
          :columns="collectionColumns"
          :rows="collectionRows"
          empty-text="还没有专栏"
          max-height="360px"
        >
          <template #cell-isPublished="{ row }">
            <span class="badge badge-pill" :class="row.isPublished ? 'badge-success' : 'badge-warning'">
              {{ row.isPublished ? '公开' : '隐藏' }}
            </span>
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

.objects-panel {
  transition: none;
}

.object-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(110px, 1fr));
  gap: var(--space-2);
}

.object-item {
  display: flex;
  flex-direction: column;
  gap: 2px;
  padding: var(--space-2) var(--space-3);
  border: 1px solid var(--border-subtle);
  border-radius: var(--radius-sm);
  background: color-mix(in srgb, var(--bg-raised) 50%, transparent);
}

.object-label {
  font: var(--text-caption);
  color: var(--text-muted);
}

.object-value {
  font: var(--text-body-sm);
  font-weight: 700;
  color: var(--text-strong);
  font-variant-numeric: tabular-nums;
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

.panel {
  transition: none;
  min-width: 0;
}

.panel-foot-hint {
  margin: var(--space-2) 0 0;
  font: var(--text-caption);
  color: var(--text-subtle);
}

.chip-list {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
}

.inline-field {
  display: inline-flex;
  align-items: center;
  gap: var(--space-2);
  flex-shrink: 0;
}

.date-label {
  font: var(--text-caption);
  color: var(--text-subtle);
  white-space: nowrap;
}

.compact-select {
  width: auto;
  padding: 4px 8px;
  border: 1px solid var(--border-default);
  border-radius: var(--radius-sm);
  background: var(--bg-raised);
  color: var(--text-default);
  font: var(--text-caption);
}

.banner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-3);
  flex-wrap: wrap;
}

.content-skeleton {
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
