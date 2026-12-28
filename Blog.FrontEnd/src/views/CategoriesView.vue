<script setup lang="ts">
import { computed } from 'vue'
import { categoryPath } from '@/utils/seo'
import { trackPageReady } from '@/utils/analytics'
import { useThemePage, type TaxonomyPageModel } from '@/ui'
import { usePageData } from '@/composables/useCurrentPageEntry'
import { useClientReadyEffect } from '@/composables/useClientReadyEffect'
import type { CategoriesRouteData } from '@/ssr/types'

/**
 * 分类墙数据控制器：数据由路由守卫预取（SSR 渲染前已就绪），
 * 归一化成 taxonomy 页面模型（kind='category'）。
 */
const page = useThemePage('taxonomy')
const { entry, key, data, loading } = usePageData<CategoriesRouteData>()

const categories = computed(() => data.value?.categories ?? [])

const model = computed<TaxonomyPageModel>(() => ({
  kind: 'category',
  eyebrow: `CATEGORIES · 共 ${categories.value.length} 个分类`,
  title: '分类墙',
  subtitle: '点击分类，查看该分类下的全部文章。',
  items: categories.value.map((category) => ({
    id: category.id,
    name: category.name,
    count: category.postCount,
    to: categoryPath(category.slug),
  })),
  loading: loading.value,
}))

useClientReadyEffect(
  () => {
    if (entry.value?.status === 'ok') {
      trackPageReady({ routeName: 'categories', targetType: 'category' })
    }
  },
  () => [key.value, entry.value?.status],
)
</script>

<template>
  <component :is="page" v-if="page" :model="model" />
</template>
