<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { getPosts, searchPosts } from '@/api/posts'
import { postListPath } from '@/utils/seo'
import {
  clearUrlSearchContext,
  createUuid,
  setUrlSearchContext,
  trackPageReady,
  trackSearchSubmit,
} from '@/utils/analytics'
import type { PageReadyContext } from '@/utils/analytics'
import type { PagedResult, PostListItemDto } from '@/types'
import { useThemePage, type PostListPageModel } from '@/ui'

/**
 * 文章列表 / 搜索结果数据控制器：只按 `keyword` 与 `page` 拉数据。
 *
 * 分类/标签筛选已迁移到各自的规范页（`/categories/{slug}`、`/tags/{slug}`），
 * 旧 `?categoryId=` / `?tagId=` 不再作为公开入口读取（按裁定不做 301、不维护）。
 * 搜索 `?keyword=` 保留，分页 `?page=N` 保留。
 */
const route = useRoute()

/** 当前主题提供的文章列表页组件 */
const page = useThemePage('post-list')

const result = ref<PagedResult<PostListItemDto> | null>(null)
const loading = ref(true)

/**
 * URL 搜索（`/posts?keyword=`）的搜索意图。
 * 同一关键词翻页复用 searchId，只上报一次 search_submit；关键词变化才算新的搜索意图。
 */
interface UrlSearchIntent {
  searchId: string
  keyword: string
  submitted: boolean
  resultCount: number
  positions: Record<string, number>
}

let activeSearch: UrlSearchIntent | null = null
/** 请求序号：watcher 重入/路由复用只认最后一次请求，避免重复上报 search_submit */
let loadSeq = 0
let disposed = false

const keyword = computed(() => String(route.query.keyword ?? '').trim())
const pageNumber = computed(() => Math.max(1, Number(route.query.page) || 1))

const headerTitle = computed(() => {
  if (keyword.value) return `搜索「${keyword.value}」`
  return '文章列表'
})

function pageTarget(kw: string, searchId: string | null): PageReadyContext {
  if (kw) return { routeName: 'post-list', targetType: 'search', searchId }
  return { routeName: 'post-list', targetType: 'list' }
}

async function load() {
  const seq = ++loadSeq
  const kw = keyword.value
  const page = pageNumber.value

  let search = activeSearch
  if (kw) {
    if (!search || search.keyword !== kw) {
      search = {
        searchId: createUuid(),
        keyword: kw,
        submitted: false,
        resultCount: 0,
        positions: {},
      }
      activeSearch = search
      clearUrlSearchContext()
    }
  } else {
    search = null
    activeSearch = null
    clearUrlSearchContext()
  }

  loading.value = true
  try {
    const res = kw
      ? await searchPosts(kw, page, 12)
      : await getPosts({
          page,
          pageSize: 12,
        })
    if (seq !== loadSeq || disposed) return
    result.value = res

    if (search && activeSearch === search) {
      const intent = search
      // 页面数据就绪先发 page_view（带 searchId），再上报一次 search_submit 并登记结果位次
      trackPageReady(pageTarget(kw, intent.searchId))
      intent.resultCount = res.total
      intent.positions = {}
      res.items.forEach((item, index) => {
        intent.positions[item.id] = (res.page - 1) * res.pageSize + index + 1
      })
      setUrlSearchContext({
        searchId: intent.searchId,
        query: kw,
        resultCount: res.total,
        keyword: kw,
        positions: intent.positions,
        path: route.path,
        routeName: 'post-list',
      })
      if (!intent.submitted) {
        trackSearchSubmit({
          searchId: intent.searchId,
          query: kw,
          resultCount: res.total,
          source: 'url-query',
        })
        intent.submitted = true
      }
    } else {
      trackPageReady(pageTarget(kw, null))
    }
  } catch {
    if (seq !== loadSeq || disposed) return
    result.value = null
    clearUrlSearchContext()
    trackPageReady(pageTarget(kw, null))
  } finally {
    if (seq === loadSeq) loading.value = false
  }
}

/** 第 N 页链接：保留搜索关键词，分页只带 page */
function pageLink(nextPage: number) {
  return postListPath({ keyword: keyword.value || undefined, page: nextPage })
}

const model = computed<PostListPageModel>(() => ({
  result: result.value,
  loading: loading.value,
  title: headerTitle.value,
  subtitle: result.value ? `共 ${result.value.total} 篇文章` : '',
  pageLink,
}))

watch([keyword, pageNumber], () => {
  void load()
})

onMounted(() => {
  void load()
})

onBeforeUnmount(() => {
  disposed = true
  loadSeq++
  activeSearch = null
  clearUrlSearchContext()
})
</script>

<template>
  <component :is="page" v-if="page" :model="model" />
</template>
