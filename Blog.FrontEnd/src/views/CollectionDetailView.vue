<script setup lang="ts">
import { computed } from 'vue'
import { collectionDetailPath } from '@/utils/seo'
import { trackPageReady } from '@/utils/analytics'
import { useThemePage, type CollectionDetailPageModel } from '@/ui'
import { usePageData } from '@/composables/useCurrentPageEntry'
import { useClientReadyEffect } from '@/composables/useClientReadyEffect'
import type { CollectionDetailRouteData } from '@/ssr/types'
import type { CollectionDetailDto } from '@/types'

/**
 * 专栏详情数据控制器：数据由路由守卫按 slug + `?page=` 预取（服务端分页）；
 * 不存在/未发布时 entry 为 not-found（SSR 404）。
 */
const themePage = useThemePage('collection-detail')
const { route, entry, key, data, loading, notFound, loadFailed, reload } = usePageData<CollectionDetailRouteData>()

const paged = computed(() => data.value?.detail ?? null)

/** 适配现有主题 UI 的 CollectionDetailDto 形状：文章列表来自当前页 */
const detail = computed<CollectionDetailDto | null>(() => {
  const value = paged.value
  if (!value) return null
  return { ...value.collection, posts: value.posts.items }
})

const total = computed(() => paged.value?.posts.total ?? 0)
const currentPage = computed(() => paged.value?.posts.page ?? 1)
const pageSize = computed(() => paged.value?.posts.pageSize ?? 12)
const totalPages = computed(() => paged.value?.posts.totalPages ?? 0)

const slug = computed(
  () => paged.value?.collection.slug || String(route.params.slug ?? ''),
)

/** 第 N 页链接：`/collections/{slug}?page=N`（第 1 页省略 page） */
function pageLink(nextPage: number): string {
  return collectionDetailPath(slug.value, nextPage)
}

function retry() {
  void reload()
}

const model = computed<CollectionDetailPageModel>(() => ({
  detail: detail.value,
  loading: loading.value,
  notFound: notFound.value,
  loadFailed: loadFailed.value,
  retry,
  total: total.value,
  page: currentPage.value,
  pageSize: pageSize.value,
  totalPages: totalPages.value,
  pageLink,
}))

useClientReadyEffect(
  () => {
    if (entry.value?.status === 'ok' && data.value?.detail) {
      trackPageReady({
        routeName: 'collection-detail',
        targetType: 'collection',
        targetId: data.value.detail.collection.id,
        targetSlug: data.value.detail.collection.slug || String(route.params.slug ?? ''),
      })
    }
  },
  () => [key.value, entry.value?.status],
)
</script>

<template>
  <component :is="themePage" v-if="themePage" :model="model" />
</template>
