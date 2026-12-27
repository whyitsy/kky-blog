<script setup lang="ts">
import { computed } from 'vue'
import { trackPageReady } from '@/utils/analytics'
import { useThemePage, type CollectionListPageModel } from '@/ui'
import { usePageData } from '@/composables/useCurrentPageEntry'
import { useClientReadyEffect } from '@/composables/useClientReadyEffect'
import type { CollectionsRouteData } from '@/ssr/types'

/**
 * 专栏列表数据控制器：数据由路由守卫预取（只读取已发布专栏）。
 */
const page = useThemePage('collection-list')
const { entry, key, data, loading } = usePageData<CollectionsRouteData>()

const collections = computed(() => data.value?.collections ?? [])

const model = computed<CollectionListPageModel>(() => ({
  collections: collections.value,
  loading: loading.value,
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
  <component :is="page" v-if="page" :model="model" />
</template>
