<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import { renderMarkdown } from '@/utils/markdown'
import { formatSiteDate } from '@/utils/date'
import { trackPageReady } from '@/utils/analytics'
import { useThemePage, type PostDetailPageModel, type TocItem } from '@/ui'
import { usePageData } from '@/composables/useCurrentPageEntry'
import { useClientReadyEffect } from '@/composables/useClientReadyEffect'
import type { PostDetailRouteData } from '@/ssr/types'

/**
 * 文章详情数据控制器：数据由路由守卫预取（SSR 用只读 by-slug 接口，不计数），
 * 这里负责渲染并净化正文、生成目录、跟踪滚动高亮/阅读进度，把展示所需内容组装成
 * `PostDetailPageModel`。标题/meta/canonical/JSON-LD 统一由 App.vue 的 head 管理器输出。
 */
const router = useRouter()
const page = useThemePage('post-detail')
const { entry, key, data, notFound, loadFailed, loading, reload } = usePageData<PostDetailRouteData>()

const post = computed(() => data.value?.post ?? null)
const activeHeading = ref('')
const readProgress = ref(0)

/**
 * 给渲染后的 `<h2>/<h3>` 依次补 `id="heading-N"`。
 * 在渲染结果字符串上做（而不是挂载后查 DOM）：锚点由数据层注入，任何主题直接 v-html 都可跳转。
 */
function injectHeadingIds(html: string): string {
  if (!html) return ''
  let index = 0
  return html.replace(/<h([23])(\s[^>]*)?>/gi, (_match, level: string, attrs?: string) => {
    // 清掉作者可能自己带的 id，避免与目录 id 冲突
    const rest = (attrs ?? '').replace(/\sid=("[^"]*"|'[^']*'|[^\s>]+)/i, '')
    return `<h${level}${rest} id="heading-${index++}">`
  })
}

const renderedContent = computed(() => {
  if (!post.value) return ''
  return injectHeadingIds(renderMarkdown(post.value.content))
})

/**
 * 从 markdown 提取 h2/h3 生成目录（与 injectHeadingIds 的编号顺序一致）。
 * 必须跳过围栏代码块：代码里的 `## 注释` 不是标题。
 * 用 computed 而不是 load 后手工 build，SSR 渲染时同样能输出目录。
 */
const computedToc = computed<TocItem[]>(() => {
  const content = post.value?.content ?? ''
  if (!content) return []
  const items: TocItem[] = []
  let inFence = false
  let fenceMarker = ''
  let idx = 0
  for (const line of content.split(/\r?\n/)) {
    const fence = line.match(/^\s*(`{3,}|~{3,})/)
    if (fence) {
      const marker = fence[1]!
      if (!inFence) {
        inFence = true
        fenceMarker = marker[0]!
      } else if (marker[0] === fenceMarker) {
        inFence = false
      }
      continue
    }
    if (inFence) continue
    const heading = line.match(/^(#{2,3})\s+(.+)$/)
    if (!heading) continue
    items.push({
      id: `heading-${idx++}`,
      text: heading[2]!.replace(/[*`]/g, ''),
      level: heading[1]!.length,
    })
  }
  return items
})

const toc = computedToc

function onScroll() {
  const el = document.documentElement
  const total = el.scrollHeight - el.clientHeight
  readProgress.value = total > 0 ? Math.min(100, Math.round((window.scrollY / total) * 100)) : 0
  let current = ''
  for (const item of toc.value) {
    const heading = document.getElementById(item.id)
    if (heading && heading.getBoundingClientRect().top < 120) current = item.id
  }
  activeHeading.value = current
}

function scrollToHeading(id: string) {
  document.getElementById(id)?.scrollIntoView({ behavior: 'smooth' })
}

function retry() {
  void reload()
}

/** 返回：有站内历史就后退，直接打开详情页时回文章列表（避免退到站外） */
function goBack() {
  if (window.history.state?.back) router.back()
  else router.push({ name: 'post-list' })
}

onMounted(() => {
  window.addEventListener('scroll', onScroll, { passive: true })
})
onBeforeUnmount(() => {
  window.removeEventListener('scroll', onScroll)
})

const publishedLabel = computed(() => formatSiteDate(post.value?.publishedAt ?? null))
const readMinutes = computed(() =>
  post.value ? Math.max(1, Math.round(post.value.wordCount / 400)) : 0,
)

const model = computed<PostDetailPageModel>(() => ({
  post: post.value,
  loading: loading.value,
  notFound: notFound.value,
  loadFailed: loadFailed.value,
  renderedContent: renderedContent.value,
  toc: toc.value,
  activeHeading: activeHeading.value,
  readProgress: readProgress.value,
  readMinutes: readMinutes.value,
  publishedLabel: publishedLabel.value,
  retry,
  goBack,
  scrollToHeading,
}))

useClientReadyEffect(
  () => {
    if (entry.value?.status === 'ok' && post.value) {
      // 数据就绪后上报 page_view（带文章 id/slug）；slug 以接口数据为准
      trackPageReady({
        routeName: 'post-detail',
        targetType: 'post',
        targetId: post.value.id,
        targetSlug: post.value.slug,
      })
    }
  },
  () => [key.value, entry.value?.status],
)
</script>

<template>
  <component :is="page" v-if="page" :model="model" />
</template>
