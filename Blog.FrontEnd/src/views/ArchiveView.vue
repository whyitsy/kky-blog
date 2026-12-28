<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { postPath } from '@/utils/seo'
import { formatSiteMonthDay } from '@/utils/date'
import { mergeArchiveGroups } from '@/utils/archive'
import { getArchivesPaged } from '@/api/posts'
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
import type { ArchiveGroupDto } from '@/types'

/**
 * 归档数据控制器：首屏（第 1 页，若干月份组）由路由守卫预取；
 * 后续页由归档页底部的视口哨兵在浏览器端懒加载追加。
 * 日期展示按站点时区统一格式化（SSR/客户端一致）。
 */
const themePage = useThemePage('archive')
const { entry, key, data, loading } = usePageData<ArchiveRouteData>()

/** 已加载的月份组（初始 groups + 懒加载追加的 groups） */
const groups = ref<ArchiveGroupDto[]>([])
/** 下一页页码 */
const nextPage = ref(1)
const hasMore = ref(false)
const loadingMore = ref(false)
const loadError = ref('')

/** 请求序号：路由数据 key 变化 / 重新进入 / 组件卸载时让在途响应失效 */
let requestSeq = 0

/** 从路由首屏数据重置追加状态（首次进入、路由数据 key 变化、数据重新加载） */
function resetFromRouteData() {
  requestSeq += 1
  const initial = data.value
  groups.value = initial ? [...initial.groups] : []
  nextPage.value = initial ? initial.page + 1 : 1
  hasMore.value = initial?.hasMore ?? false
  loadingMore.value = false
  loadError.value = ''
}

// key 变化（站内重新进入/query 变化）或路由数据更新时，从首屏数据重新开始
watch([key, data], resetFromRouteData, { immediate: true })

onBeforeUnmount(() => {
  // 丢弃卸载后才返回的过期响应
  requestSeq += 1
})

/** 加载更早的归档（下一页月份组），并发时忽略重复调用；失败不自动重试 */
async function loadMore(): Promise<void> {
  if (loadingMore.value || !hasMore.value) return
  const initial = data.value
  if (!initial) return

  const seq = requestSeq
  const expectedKey = key.value
  loadingMore.value = true
  loadError.value = ''

  try {
    const result = await getArchivesPaged({
      page: nextPage.value,
      pageSize: initial.pageSize,
    })
    // 路由切换/数据重置后返回的过期响应直接丢弃
    if (seq !== requestSeq || expectedKey !== key.value) return
    groups.value = mergeArchiveGroups(groups.value, result.groups)
    nextPage.value = result.page + 1
    hasMore.value = result.hasMore
  } catch (error) {
    if (seq !== requestSeq || expectedKey !== key.value) return
    console.error('[archive] 加载更早的归档失败：', error instanceof Error ? error.message : error)
    loadError.value = '加载更早的归档失败，请稍后重试'
  } finally {
    if (seq === requestSeq && expectedKey === key.value) loadingMore.value = false
  }
}

function requestLoadMore(): void {
  void loadMore()
}

/** 全部已发布文章数（不是已加载文章数） */
const total = computed(() => data.value?.totalPosts ?? 0)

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
  loadingMore: loadingMore.value,
  hasMore: hasMore.value,
  loadError: loadError.value,
  loadMore: requestLoadMore,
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
  <component :is="themePage" v-if="themePage" :model="model" />
</template>
