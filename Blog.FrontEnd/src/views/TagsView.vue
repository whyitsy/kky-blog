<script setup lang="ts">
import { computed } from 'vue'
import { tagPath } from '@/utils/seo'
import { trackPageReady } from '@/utils/analytics'
import { useThemePage, type TaxonomyPageModel } from '@/ui'
import { usePageData } from '@/composables/useCurrentPageEntry'
import { useClientReadyEffect } from '@/composables/useClientReadyEffect'
import type { TagsRouteData } from '@/ssr/types'

/**
 * 标签墙数据控制器：数据由路由守卫预取（SSR 渲染前已就绪），
 * 归一化成 taxonomy 页面模型（kind='tag'）；视觉由主题的 taxonomy 页面组件统一渲染。
 */
const page = useThemePage('taxonomy')
const { entry, key, data, loading } = usePageData<TagsRouteData>()

const tags = computed(() => data.value?.tags ?? [])

const model = computed<TaxonomyPageModel>(() => ({
  kind: 'tag',
  eyebrow: `TAGS · 共 ${tags.value.length} 个标签`,
  title: '标签墙',
  subtitle: '点击标签，查看该标签下的全部文章。',
  items: tags.value.map((tag) => ({
    id: tag.id,
    name: tag.name,
    count: tag.postCount,
    to: tagPath(tag.slug),
  })),
  loading: loading.value,
}))

useClientReadyEffect(
  () => {
    if (entry.value?.status === 'ok') {
      trackPageReady({ routeName: 'tags', targetType: 'tag' })
    }
  },
  () => [key.value, entry.value?.status],
)
</script>

<template>
  <component :is="page" v-if="page" :model="model" />
</template>
