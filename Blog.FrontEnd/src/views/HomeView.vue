<script setup lang="ts">
import { computed } from 'vue'
import { homePagePath } from '@/utils/seo'
import { trackPageReady } from '@/utils/analytics'
import { useThemePage, type HomePageModel } from '@/ui'
import { usePageData } from '@/composables/useCurrentPageEntry'
import { useClientReadyEffect } from '@/composables/useClientReadyEffect'
import type { HomeRouteData } from '@/ssr/types'

/**
 * 首页数据控制器：数据由路由守卫在 SSR/导航前预取（最新文章 + 侧栏标签/专栏），
 * 这里只把“已加载的数据”组装成 `HomePageModel`；视觉/布局全部由主题的 home 页面组件渲染。
 */
const page = useThemePage('home')
const { entry, key, data } = usePageData<HomeRouteData>()

/** 第 N 页链接：首页分页用 `/?page=N`，第 1 页回到 `/` */
function pageLink(nextPage: number) {
  return homePagePath(nextPage)
}

const model = computed<HomePageModel>(() => ({
  result: data.value?.result ?? null,
  loading: entry.value === undefined,
  pageLink,
  tags: data.value?.tags ?? [],
  collections: data.value?.collections ?? [],
}))

useClientReadyEffect(
  () => {
    if (entry.value?.status === 'ok') {
      // 数据就绪后上报 page_view；同一路径 30 秒内去重与离页由 lifecycle 统一处理
      trackPageReady({ routeName: 'home', targetType: 'home' })
    }
  },
  () => [key.value, entry.value?.status],
)
</script>

<template>
  <component :is="page" v-if="page" :model="model" />
</template>
