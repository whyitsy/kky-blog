<script setup lang="ts">
import { computed } from 'vue'
import { RouterView, useRoute } from 'vue-router'
import { useHead } from '@unhead/vue'
import RouteProgress from '@/ui/components/RouteProgress.vue'
import { useSiteStore } from '@/stores/site'
import { usePageDataStore } from '@/stores/pageData'
import { useRuntimeStore } from '@/stores/runtime'
import { resolveCurrentSeo } from '@/seo/current'
import { buildHeadEntries } from '@/seo/meta'
import { DEFAULT_SITE_NAME } from '@/utils/site'

/**
 * 应用根组件。
 *
 * 只放两件跨布局的东西：
 *   · 顶部路由加载条（公开站 / 后台 / 作者区 / 登录页共用同一套切换反馈）；
 *   · 路由出口（具体导航/页脚/布局由各 Layout 决定）。
 *
 * 这里统一驱动 head 管理器（@unhead/vue）：title / description / canonical / robots /
 * OG / Twitter / JSON-LD 全部来自同一份 `resolveCurrentSeo` 纯函数结果。
 * SSR 时 entry-server 用同一函数产出的 seo 设置 Link 头；浏览器路由切换时 unhead 会
 * 自动替换/移除旧页面的标签（包括 JSON-LD），不再有任何手工 document.title 写入。
 */
const route = useRoute()
const site = useSiteStore()
const pageData = usePageDataStore()
const runtime = useRuntimeStore()

const seo = computed(() =>
  resolveCurrentSeo({
    route: { name: route.name, meta: route.meta, params: route.params, query: route.query },
    site: { config: site.config, socialLinks: site.socialLinks },
    entries: pageData.entries,
    publicBaseUrl: runtime.publicBaseUrl,
    defaultSiteName: DEFAULT_SITE_NAME,
  }),
)

// 输入项直接由纯函数构建；类型上交给 unhead 的宽松 HeadInput
useHead(computed(() => buildHeadEntries(seo.value)) as never)
</script>

<template>
  <RouteProgress />
  <RouterView />
</template>
