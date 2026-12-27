<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { getPosts } from '@/api/posts'
import { getTags } from '@/api/tags'
import { getCollections } from '@/api/collections'
import { homePagePath } from '@/utils/seo'
import { trackPageReady } from '@/utils/analytics'
import type {
  CollectionDto,
  PagedResult,
  PostListItemDto,
  TagDto,
} from '@/types'
import { useThemePage, type HomePageModel } from '@/ui'

/**
 * 首页数据控制器：拉最新文章、处理翻页，把数据组装成 `HomePageModel`。
 * 视觉/布局全部由主题的 home 页面组件渲染（这里没有模板与样式）。
 */
const route = useRoute()

/** 当前主题提供的首页组件；主题不提供时为 null（渲染兜底空态） */
const page = useThemePage('home')

const result = ref<PagedResult<PostListItemDto> | null>(null)
const loading = ref(true)

/** 请求序号：翻页/路由复用可能并发触发 load，只有最后一次请求允许写结果与上报 */
let loadSeq = 0
let disposed = false

/** 侧栏数据：热门标签 + 精选专栏（只拉一次，失败按空列表处理） */
const tags = ref<TagDto[]>([])
const collections = ref<CollectionDto[]>([])

async function loadSidebar() {
  const [allTags, allCollections] = await Promise.all([
    getTags().catch(() => [] as TagDto[]),
    getCollections().catch(() => [] as CollectionDto[]),
  ])
  tags.value = [...allTags].sort((a, b) => b.postCount - a.postCount).slice(0, 10)
  collections.value = [...allCollections].sort((a, b) => a.sortOrder - b.sortOrder).slice(0, 3)
}

async function load(pageNumber: number) {
  const seq = ++loadSeq
  loading.value = true
  try {
    const res = await getPosts({ page: pageNumber, pageSize: 12 })
    if (seq !== loadSeq) return
    result.value = res
  } catch {
    if (seq !== loadSeq) return
    result.value = null
  } finally {
    if (seq === loadSeq) {
      loading.value = false
      if (!disposed) {
        // 数据就绪后上报 page_view；同一路径 30 秒内去重与离页由 lifecycle 统一处理
        trackPageReady({ routeName: 'home', targetType: 'home' })
      }
    }
  }
}

/** 第 N 页链接：首页分页用 `/?page=N`，第 1 页回到 `/` */
function pageLink(nextPage: number) {
  return homePagePath(nextPage)
}

const model = computed<HomePageModel>(() => ({
  result: result.value,
  loading: loading.value,
  pageLink,
  tags: tags.value,
  collections: collections.value,
}))

watch(
  () => route.query.page,
  (p) => load(Math.max(1, Number(p) || 1)),
)

onMounted(() => {
  void load(Math.max(1, Number(route.query.page) || 1))
  void loadSidebar()
})

onBeforeUnmount(() => {
  disposed = true
  loadSeq++
})
</script>

<template>
  <component :is="page" v-if="page" :model="model" />
</template>
