<script setup lang="ts">
import { onMounted, ref } from 'vue'

/**
 * 仅客户端渲染的插槽：SSR 与客户端首次 hydration 都输出 fallback（默认空），
 * mounted 后再显示 slot 内容。用于搜索弹窗、主题切换器、Giscus 等浏览器专属浮层/组件，
 * 避免在服务端访问 document/window 或出现 hydration mismatch。
 */
const mounted = ref(false)
onMounted(() => {
  mounted.value = true
})
</script>

<template>
  <slot v-if="mounted" />
  <slot v-else name="fallback" />
</template>
