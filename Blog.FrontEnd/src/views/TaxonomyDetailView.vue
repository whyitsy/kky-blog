<script setup lang="ts">
import { computed } from 'vue'
import { categoryPath, tagPath, taxonomyPagePath } from '@/utils/seo'
import { trackPageReady } from '@/utils/analytics'
import { useThemePage, type PostListPageModel } from '@/ui'
import { usePageData } from '@/composables/useCurrentPageEntry'
import { useClientReadyEffect } from '@/composables/useClientReadyEffect'
import type { TaxonomyRouteData } from '@/ssr/types'

/**
 * 分类 / 标签详情数据控制器（`/categories/{slug}`、`/tags/{slug}`）。
 * 数据由路由守卫按 slug 预取；不存在时 entry 为 not-found（SSR 返回 404）。
 */
const page = useThemePage('post-list')
const { route, entry, key, data, loading, notFound, loadFailed } = usePageData<TaxonomyRouteData>()

const kind = computed<'category' | 'tag'>(() => (route.name === 'tag-detail' ? 'tag' : 'category'))
const slug = computed(() => String(route.params.slug ?? ''))

const taxonomy = computed(() => data.value?.taxonomy ?? null)
const result = computed(() => data.value?.result ?? null)

const kindLabel = computed(() => (kind.value === 'tag' ? '标签' : '分类'))
const basePath = computed(() =>
  kind.value === 'tag' ? tagPath(slug.value) : categoryPath(slug.value),
)

const headerTitle = computed(() => {
  if (notFound.value) return `${kindLabel.value}不存在`
  if (taxonomy.value) return `${kindLabel.value}：${taxonomy.value.name}`
  return kindLabel.value
})

const subtitle = computed(() => {
  if (loading.value) return ''
  if (notFound.value) return `该${kindLabel.value}可能已被删除，或尚未发布。`
  if (loadFailed.value) return '加载失败，请稍后重试。'
  return result.value ? `共 ${result.value.total} 篇文章` : ''
})

function pageLink(nextPage: number) {
  return taxonomyPagePath(basePath.value, nextPage)
}

useClientReadyEffect(
  () => {
    if (entry.value?.status === 'ok' && data.value?.taxonomy) {
      trackPageReady({
        routeName: kind.value === 'tag' ? 'tag-detail' : 'category-detail',
        targetType: kind.value,
        targetId: data.value.taxonomy.id,
        targetSlug: slug.value,
      })
    }
  },
  () => [key.value, entry.value?.status],
)

const model = computed<PostListPageModel>(() => ({
  result: result.value,
  loading: loading.value,
  title: headerTitle.value,
  subtitle: subtitle.value,
  pageLink,
}))
</script>

<template>
  <component :is="page" v-if="page" :model="model" />
</template>
