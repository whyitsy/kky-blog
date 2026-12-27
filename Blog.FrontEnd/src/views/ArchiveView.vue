<script setup lang="ts">
import { computed } from 'vue'
import { postPath } from '@/utils/seo'
import { formatSiteMonthDay } from '@/utils/date'
import { trackPageReady } from '@/utils/analytics'
import {
  useThemePage,
  type ArchiveMonthModel,
  type ArchivePageModel,
  type ArchiveYearModel,
} from '@/ui'
import { usePageData } from '@/composables/useCurrentPageEntry'
import { useClientReadyEffect } from '@/composables/useClientReadyEffect'
import type { ArchiveRouteData } from '@/ssr/types'

/**
 * 归档数据控制器：数据由路由守卫预取；日期展示按站点时区统一格式化（SSR/客户端一致）。
 */
const page = useThemePage('archive')
const { entry, key, data, loading } = usePageData<ArchiveRouteData>()

const groups = computed(() => data.value?.groups ?? [])
const total = computed(() => groups.value.reduce((sum, g) => sum + g.items.length, 0))

/** 按年份再分组（年月 → 年），年份倒序 */
const years = computed<ArchiveYearModel[]>(() => {
  const map = new Map<number, ArchiveMonthModel[]>()
  for (const group of groups.value) {
    const months = map.get(group.year) ?? []
    months.push({
      month: group.month,
      items: group.items.map((item) => ({
        id: item.id,
        slug: item.slug,
        to: postPath(item.slug),
        title: item.title,
        dateLabel: formatSiteMonthDay(item.publishedAt),
        publishedAt: item.publishedAt,
      })),
    })
    map.set(group.year, months)
  }
  return [...map.entries()]
    .sort((a, b) => b[0] - a[0])
    .map(([year, months]) => ({ year, months }))
})

const model = computed<ArchivePageModel>(() => ({
  total: total.value,
  loading: loading.value,
  years: years.value,
}))

useClientReadyEffect(
  () => {
    if (entry.value?.status === 'ok') {
      trackPageReady({ routeName: 'archive', targetType: 'archive' })
    }
  },
  () => [key.value, entry.value?.status],
)
</script>

<template>
  <component :is="page" v-if="page" :model="model" />
</template>
