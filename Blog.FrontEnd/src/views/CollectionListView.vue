<script setup lang="ts">
import { computed } from 'vue'
import { collectionListPath } from '@/utils/seo'
import { trackPageReady } from '@/utils/analytics'
import { useThemePage, type CollectionListPageModel } from '@/ui'
import { usePageData } from '@/composables/useCurrentPageEntry'
import { useClientReadyEffect } from '@/composables/useClientReadyEffect'
import type { CollectionsRouteData } from '@/ssr/types'

/**
 * 专栏列表数据控制器：数据由路由守卫按 `?page=` 预取（只读取已发布专栏，服务端分页）。
 */
const themePage = useThemePage('collection-list')
const { entry, key, data, loading } = usePageData<CollectionsRouteData>()

const collections = computed(() => data.value?.result.items ?? [])
const total = computed(() => data.value?.result.total ?? 0)
const currentPage = computed(() => data.value?.result.page ?? 1)
const totalPages = computed(() => data.value?.result.totalPages ?? 0)

/** 第 N 页链接：`/collections?page=N`（第 1 页省略 page） */
function pageLink(nextPage: number): string {
  return collectionListPath(nextPage)
}

const model = computed<CollectionListPageModel>(() => ({
  collections: collections.value,
  loading: loading.value,
  total: total.value,
  page: currentPage.value,
  totalPages: totalPages.value,
  pageLink,
}))

useClientReadyEffect(
  () => {
    if (entry.value?.status === 'ok') {
      trackPageReady({ routeName: 'collections', targetType: 'collection' })
    }
  },
  () => [key.value, entry.value?.status],
)
</script>

<template>
  <component :is="themePage" v-if="themePage" :model="model" />
</template>
