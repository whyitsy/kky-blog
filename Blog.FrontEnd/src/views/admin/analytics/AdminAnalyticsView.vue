<script setup lang="ts">
/**
 * 数据看板外壳：7 个页签（子路由懒加载）+ 全局时间范围条。
 * - 页签切换用子路由（可收藏、可后退）；范围/对比/陈旧阈值等同步到 URL query；
 * - 默认页签为总览；`/admin` 仍是文章管理（未改变）；
 * - ECharts 只在各页签的图表组件挂载后动态加载，不在本外壳/公开站主包中静态引入。
 */
import { computed, onMounted, ref } from 'vue'
import { RouterLink, RouterView, useRoute, useRouter } from 'vue-router'
import AnalyticsDateRange from '@/components/admin/analytics/AnalyticsDateRange.vue'
import { provideAnalyticsContext, type AnalyticsRange } from '@/composables/analyticsContext'
import {
  resolvePresetRange,
  validateRange,
  type RangePreset,
} from '@/utils/analyticsFormat'

interface AnalyticsTab {
  name: string
  path: string
  label: string
  usesRange: boolean
  compare: boolean
}

const TABS: AnalyticsTab[] = [
  { name: 'admin-analytics-overview', path: '/admin/analytics/overview', label: '总览', usesRange: true, compare: true },
  { name: 'admin-analytics-content', path: '/admin/analytics/content', label: '内容', usesRange: true, compare: false },
  { name: 'admin-analytics-traffic', path: '/admin/analytics/traffic', label: '流量', usesRange: true, compare: false },
  { name: 'admin-analytics-audience', path: '/admin/analytics/audience', label: '读者', usesRange: true, compare: false },
  { name: 'admin-analytics-search', path: '/admin/analytics/search', label: '搜索', usesRange: true, compare: false },
  { name: 'admin-analytics-seo', path: '/admin/analytics/seo', label: 'SEO', usesRange: false, compare: false },
  { name: 'admin-analytics-ops', path: '/admin/analytics/ops', label: '运维与安全', usesRange: true, compare: false },
]

const route = useRoute()
const router = useRouter()

function queryString(value: unknown): string {
  if (typeof value === 'string') return value
  if (Array.isArray(value) && typeof value[0] === 'string') return value[0]
  return ''
}

const preset = computed<RangePreset>(() => {
  const raw = queryString(route.query.range)
  if (raw === '7' || raw === '30' || raw === '90' || raw === '365' || raw === 'custom') return raw
  // 没有 range 但有显式 from/to：视为自定义；否则默认 30 天
  return queryString(route.query.from) || queryString(route.query.to) ? 'custom' : '30'
})

const defaultRange = computed(() =>
  resolvePresetRange(preset.value === 'custom' ? 30 : Number(preset.value)),
)

const range = computed<AnalyticsRange>(() => ({
  from: queryString(route.query.from) || defaultRange.value.from,
  to: queryString(route.query.to) || defaultRange.value.to,
}))

const compareEnabled = computed(() => queryString(route.query.compare) !== '0')
const refreshKey = ref(0)

const activeTab = computed<AnalyticsTab>(
  () => TABS.find((tab) => tab.name === route.name || tab.path === route.path) ?? TABS[0],
)

/** 页签链接保留时间范围/对比/陈旧阈值，切页签不丢筛选 */
const tabQuery = computed<Record<string, string>>(() => {
  const query: Record<string, string> = {
    from: range.value.from,
    to: range.value.to,
    range: preset.value,
  }
  const stale = queryString(route.query.staleMonths)
  if (stale) query.staleMonths = stale
  if (!compareEnabled.value) query.compare = '0'
  return query
})

provideAnalyticsContext({ range, refreshKey, compareEnabled })

function plainQuery(): Record<string, string> {
  const next: Record<string, string> = {}
  for (const [key, value] of Object.entries(route.query)) {
    const text = queryString(value)
    if (text) next[key] = text
  }
  return next
}

function applyPreset(value: Exclude<RangePreset, 'custom'>): void {
  const next = resolvePresetRange(Number(value))
  void router.replace({
    query: { ...plainQuery(), from: next.from, to: next.to, range: value },
  })
}

function applyCustom(next: { from: string; to: string }): void {
  // 组件侧已校验；这里再兜底一次，非法区间不写入 URL（由后端最终校验）
  if (validateRange(next.from, next.to)) return
  void router.replace({
    query: { ...plainQuery(), from: next.from, to: next.to, range: 'custom' },
  })
}

function setCompare(value: boolean): void {
  const next = plainQuery()
  if (value) delete next.compare
  else next.compare = '0'
  void router.replace({ query: next })
}

function refresh(): void {
  refreshKey.value += 1
}

onMounted(() => {
  // 首次进入没有显式 from/to 时，把默认范围写进 URL，保证可收藏/可后退
  if (queryString(route.query.from) && queryString(route.query.to)) return
  const basePreset = preset.value === 'custom' ? '30' : preset.value
  const next = resolvePresetRange(Number(basePreset))
  void router.replace({
    query: { ...plainQuery(), from: next.from, to: next.to, range: basePreset },
  })
})
</script>

<template>
  <section class="admin-analytics">
    <nav class="analytics-tabs" aria-label="数据看板页签">
      <RouterLink
        v-for="tab in TABS"
        :key="tab.name"
        :to="{ path: tab.path, query: tabQuery }"
        class="analytics-tab-link"
        :class="{ active: activeTab.name === tab.name }"
        :aria-current="activeTab.name === tab.name ? 'page' : undefined"
      >
        {{ tab.label }}
      </RouterLink>
    </nav>

    <AnalyticsDateRange
      v-if="activeTab.usesRange"
      :from="range.from"
      :to="range.to"
      :preset="preset"
      :compare="compareEnabled"
      :show-compare="activeTab.compare"
      @preset="applyPreset"
      @custom="applyCustom"
      @update:compare="setCompare"
      @refresh="refresh"
    />

    <div class="analytics-tab-body">
      <RouterView v-slot="{ Component, route: tabRoute }">
        <Transition name="analytics-tab" mode="out-in">
          <component
            :is="Component"
            v-if="Component"
            :key="tabRoute.name ?? tabRoute.path"
          />
        </Transition>
      </RouterView>
    </div>
  </section>
</template>

<style scoped>
.admin-analytics {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  min-width: 0;
}

.analytics-tabs {
  display: flex;
  align-items: center;
  gap: var(--space-1);
  overflow-x: auto;
  padding-bottom: 2px;
  border-bottom: 1px solid var(--border-subtle);
  scrollbar-width: thin;
}

.analytics-tab-link {
  flex-shrink: 0;
  padding: var(--space-2) var(--space-3);
  border-bottom: 2px solid transparent;
  border-radius: var(--radius-sm) var(--radius-sm) 0 0;
  font: var(--text-body-sm);
  font-weight: 500;
  color: var(--text-muted);
  white-space: nowrap;
  transition:
    color var(--transition-fast),
    border-color var(--transition-fast),
    background var(--transition-fast);
}
.analytics-tab-link:hover {
  color: var(--text-strong);
  background: var(--bg-raised);
}
.analytics-tab-link.active {
  color: var(--brand-500);
  border-bottom-color: var(--brand-500);
  font-weight: 600;
}

.analytics-tab-body {
  min-width: 0;
}

/* 页签切换：淡入 + 轻微位移（只动 opacity/transform）；外层 AdminLayout 的 page 过渡保留 */
.analytics-tab-enter-active {
  transition:
    opacity 260ms ease,
    transform 280ms var(--ease-out-expo);
}
.analytics-tab-leave-active {
  transition:
    opacity 140ms ease,
    transform 140ms ease;
}
.analytics-tab-enter-from {
  opacity: 0;
  transform: translateY(10px);
}
.analytics-tab-leave-to {
  opacity: 0;
  transform: translateY(-6px);
}

/* 页签首屏：直接子块按顺序轻微上浮；数据刷新不重挂载组件，因此不会重复播放 */
@keyframes analytics-rise {
  from {
    opacity: 0;
    transform: translateY(10px);
  }
  to {
    opacity: 1;
    transform: none;
  }
}

:deep(.analytics-tab > *) {
  animation: analytics-rise 360ms var(--ease-out-expo) backwards;
}
:deep(.analytics-tab > *:nth-child(1)) {
  animation-delay: 0ms;
}
:deep(.analytics-tab > *:nth-child(2)) {
  animation-delay: 40ms;
}
:deep(.analytics-tab > *:nth-child(3)) {
  animation-delay: 80ms;
}
:deep(.analytics-tab > *:nth-child(4)) {
  animation-delay: 120ms;
}
:deep(.analytics-tab > *:nth-child(5)) {
  animation-delay: 160ms;
}
:deep(.analytics-tab > *:nth-child(6)) {
  animation-delay: 200ms;
}
:deep(.analytics-tab > *:nth-child(7)) {
  animation-delay: 240ms;
}
:deep(.analytics-tab > *:nth-child(8)) {
  animation-delay: 280ms;
}
:deep(.analytics-tab > *:nth-child(9)) {
  animation-delay: 320ms;
}
:deep(.analytics-tab > *:nth-child(10)) {
  animation-delay: 360ms;
}

/* KPI 网格本身不整体上浮，改为卡片逐个轻微上浮；图表双列网格同样逐个出现 */
:deep(.analytics-tab > .kpi-grid),
:deep(.analytics-tab > .analytics-grid) {
  animation: none;
}
:deep(.analytics-tab > .kpi-grid > *) {
  animation: analytics-rise 320ms var(--ease-out-expo) backwards;
}
:deep(.analytics-tab > .kpi-grid > *:nth-child(1)) {
  animation-delay: 60ms;
}
:deep(.analytics-tab > .kpi-grid > *:nth-child(2)) {
  animation-delay: 95ms;
}
:deep(.analytics-tab > .kpi-grid > *:nth-child(3)) {
  animation-delay: 130ms;
}
:deep(.analytics-tab > .kpi-grid > *:nth-child(4)) {
  animation-delay: 165ms;
}
:deep(.analytics-tab > .kpi-grid > *:nth-child(5)) {
  animation-delay: 200ms;
}
:deep(.analytics-tab > .kpi-grid > *:nth-child(6)) {
  animation-delay: 235ms;
}
:deep(.analytics-tab > .kpi-grid > *:nth-child(7)) {
  animation-delay: 270ms;
}
:deep(.analytics-tab > .kpi-grid > *:nth-child(8)) {
  animation-delay: 305ms;
}
:deep(.analytics-tab > .analytics-grid > *) {
  animation: analytics-rise 360ms var(--ease-out-expo) backwards;
}
:deep(.analytics-tab > .analytics-grid > *:nth-child(1)) {
  animation-delay: 100ms;
}
:deep(.analytics-tab > .analytics-grid > *:nth-child(2)) {
  animation-delay: 150ms;
}
:deep(.analytics-tab > .analytics-grid > *:nth-child(3)) {
  animation-delay: 200ms;
}

@media (prefers-reduced-motion: reduce) {
  :deep(.analytics-tab > *),
  :deep(.analytics-tab > .kpi-grid > *),
  :deep(.analytics-tab > .analytics-grid > *) {
    animation: none;
  }
  .analytics-tab-enter-active,
  .analytics-tab-leave-active {
    transition: none;
  }
  .analytics-tab-enter-from,
  .analytics-tab-leave-to {
    opacity: 1;
    transform: none;
  }
}

@media (max-width: 880px) {
  .analytics-tab-link {
    padding: var(--space-2);
    font-size: 14px;
  }
}
</style>
