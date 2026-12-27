<script setup lang="ts">
import { computed } from 'vue'
import { trackPageReady } from '@/utils/analytics'
import { useThemePage, type CollectionDetailPageModel } from '@/ui'
import { usePageData } from '@/composables/useCurrentPageEntry'
import { useClientReadyEffect } from '@/composables/useClientReadyEffect'
import type { CollectionDetailRouteData } from '@/ssr/types'

/**
 * 专栏详情数据控制器：数据由路由守卫按 slug 预取；不存在时 entry 为 not-found（SSR 404）。
 */
const page = useThemePage('collection-detail')
const { route, entry, key, data, loading, notFound, loadFailed, reload } = usePageData<CollectionDetailRouteData>()

const detail = computed(() => data.value?.detail ?? null)

function retry() {
  void reload()
}

const model = computed<CollectionDetailPageModel>(() => ({
  detail: detail.value,
  loading: loading.value,
  notFound: notFound.value,
  loadFailed: loadFailed.value,
  retry,
}))

useClientReadyEffect(
  () => {
    if (entry.value?.status === 'ok' && data.value?.detail) {
      trackPageReady({
        routeName: 'collection-detail',
        targetType: 'collection',
        targetId: data.value.detail.id,
        targetSlug: data.value.detail.slug || String(route.params.slug ?? ''),
      })
    }
  },
  () => [key.value, entry.value?.status],
)
</script>

<template>
  <component :is="page" v-if="page" :model="model" />
</template>
