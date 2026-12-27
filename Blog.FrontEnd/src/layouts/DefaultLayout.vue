<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { RouterView, useRoute } from 'vue-router'
import { getActivePinia } from 'pinia'
import { useThemeStore, SearchModal, ThemeSwitcher } from '@/ui'
import ClientOnly from '@/ui/components/ClientOnly.vue'
import { useSiteStore } from '@/stores/site'
import { usePageDataStore } from '@/stores/pageData'
import { routeDataKey } from '@/ssr/routeKeys'
import { ensureRouteData } from '@/ssr/routeData'

/**
 * 公开站外壳。
 *
 * 具体导航/页脚/整体布局由**当前主题的 shell** 决定（换主题 = 换布局）；
 * 这里只做三件与主题无关的事：
 *   1. 把路由页面放进主题 shell 的默认插槽；
 *   2. 站点配置由路由守卫预取（SSR 渲染前已就绪；这里保留 onMounted 兜底）；
 *   3. 挂全局浮层：搜索弹窗 + 主题切换器（仅客户端挂载，避免 Teleport/document 的 SSR 问题）。
 */
const route = useRoute()
const site = useSiteStore()
const theme = useThemeStore()
const pageData = usePageDataStore()

onMounted(() => {
  void site.ensureLoaded()
})

/** 客户端站内跳转时若上游失败，守卫会把该路由数据标为 error；在这里统一显示错误态并提供重试 */
const entry = computed(() => pageData.get(routeDataKey(route)))
const loadError = computed(() => route.meta.public === true && entry.value?.status === 'error')
const retrying = ref(false)

async function retry() {
  const pinia = getActivePinia()
  if (!pinia) return
  retrying.value = true
  try {
    await ensureRouteData(pinia, route, { force: true, isServer: false })
  } finally {
    retrying.value = false
  }
}
</script>

<template>
  <component :is="theme.shell">
    <div v-if="loadError" class="container" style="padding: 96px 0 64px">
      <section class="card" style="padding: 32px; text-align: center">
        <p class="eyebrow">LOAD ERROR</p>
        <h1 class="section-title" style="margin-bottom: 12px">加载失败</h1>
        <p class="page-sub" style="margin-bottom: 20px">服务暂时不可用，请稍后重试。</p>
        <button type="button" class="btn btn-primary" :disabled="retrying" @click="retry">
          {{ retrying ? '加载中…' : '重新加载' }}
        </button>
      </section>
    </div>
    <RouterView v-else v-slot="{ Component }">
      <Transition name="page" mode="out-in">
        <component :is="Component" />
      </Transition>
    </RouterView>
  </component>
  <ClientOnly>
    <SearchModal />
  </ClientOnly>
  <ClientOnly>
    <ThemeSwitcher />
  </ClientOnly>
</template>
