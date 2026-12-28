<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref, watch } from 'vue'

/**
 * 视口懒加载哨兵（主题无关，归档页复用）：
 *   · 哨兵接近/进入视口时自动触发 `load`（rootMargin 约 300px，提前预载）；
 *   · 加载完成后若哨兵仍在视口（例如第一页内容很短），在已加载条目有增长时继续自动加载下一页；
 *   · 失败后不自动重试，展示错误文案与可键盘聚焦的重试按钮；
 *   · 没有 IntersectionObserver 或需要手动时，始终提供可键盘聚焦的「加载更早的归档」按钮；
 *   · SSR 安全：仅在 onMounted 后访问 IntersectionObserver，模板初始渲染不依赖浏览器 API；
 *   · 组件卸载时 disconnect。
 *
 * 进度保护：`loaded` 相对上一次自动请求没有增长时不再自动续载，
 * 避免后端异常（`hasMore` 恒为 true 但返回空页）导致并发请求或死循环；手动按钮仍可用。
 */
const props = defineProps<{
  /** 正在加载下一页（ArchivePageModel.loadingMore） */
  loading: boolean
  /** 是否还有更多数据（ArchivePageModel.hasMore） */
  hasMore: boolean
  /** 已加载条目数（用于进度文案与自动续载保护） */
  loaded: number
  /** 全部条目数（仅用于进度文案） */
  total: number
  /** 加载失败文案；空串表示无错误（ArchivePageModel.loadError） */
  error?: string
}>()

const emit = defineEmits<{ (e: 'load'): void }>()

const root = ref<HTMLElement | null>(null)
/** 哨兵当前是否在视口（含 rootMargin）内 */
let visible = false
/** 上一次自动请求时已加载的条目数（进度保护） */
let lastAutoLoaded = -1
let observer: IntersectionObserver | null = null
let mounted = false

function requestLoad(): void {
  emit('load')
}

/** 满足自动加载条件时触发；同一 loaded 值只自动触发一次，避免重复回调造成并发/死循环 */
function autoLoad(): void {
  if (!mounted || !visible) return
  if (props.loading || props.error || !props.hasMore) return
  if (props.loaded === lastAutoLoaded) return
  lastAutoLoaded = props.loaded
  emit('load')
}

onMounted(() => {
  mounted = true
  if (typeof IntersectionObserver === 'undefined' || !root.value) return
  observer = new IntersectionObserver(
    (entries) => {
      const entry = entries[entries.length - 1]
      visible = Boolean(entry?.isIntersecting)
      if (visible) autoLoad()
    },
    // 提前约 300px 预载，滚动到哨兵之前就开始请求
    { rootMargin: '300px 0px' },
  )
  observer.observe(root.value)
})

onBeforeUnmount(() => {
  mounted = false
  visible = false
  observer?.disconnect()
  observer = null
})

// 加载结束 / 错误 / hasMore / 已加载数量变化后：若哨兵仍在视口且满足条件，继续自动加载下一页
watch(
  () => [props.loading, props.hasMore, props.error, props.loaded] as const,
  () => {
    if (!props.loading) autoLoad()
  },
)
</script>

<template>
  <div ref="root" class="load-more-sentinel">
    <p v-if="loading" class="load-more-status" role="status" aria-live="polite">
      正在加载更早的归档…
    </p>

    <template v-else-if="error">
      <p class="load-more-status is-error" role="status" aria-live="polite">{{ error }}</p>
      <button type="button" class="load-more-btn btn btn-ghost" @click="requestLoad">
        重试加载更早的归档
      </button>
    </template>

    <template v-else-if="!hasMore">
      <p class="load-more-status" role="status" aria-live="polite">已加载全部归档</p>
    </template>

    <template v-else>
      <p class="load-more-progress">已加载 {{ loaded }} / {{ total }} 篇</p>
      <button type="button" class="load-more-btn btn btn-ghost" @click="requestLoad">
        加载更早的归档
      </button>
    </template>
  </div>
</template>

<style scoped>
.load-more-sentinel {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: var(--space-2);
  width: 100%;
  max-width: 100%;
  padding: var(--space-8) 0 var(--space-4);
  text-align: center;
  overflow-wrap: anywhere;
}

.load-more-status,
.load-more-progress {
  margin: 0;
  font: var(--text-caption);
  color: var(--text-subtle);
  letter-spacing: 0.04em;
}

.load-more-status.is-error {
  color: var(--status-danger);
}

.load-more-btn {
  max-width: 100%;
  white-space: normal;
}
</style>
