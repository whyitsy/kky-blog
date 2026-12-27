<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { getPosts, searchPosts } from '@/api/posts'
import { getCategories } from '@/api/categories'
import { getTags } from '@/api/tags'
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
 * 文章列表数据控制器：按 keyword / tagId / categoryId / page 拉数据，
 * 并把「标题/篇数」归一化成页面模型（搜索、标签筛选、分类筛选共用同一套文案规则）。
 */
const route = useRoute()
const router = useRouter()

/** 当前主题提供的文章列表页组件 */
const page = useThemePage('post-list')

const result = ref<PagedResult<PostListItemDto> | null>(null)
const loading = ref(true)
const filterName = ref('')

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

const keyword = computed(() => String(route.query.keyword ?? ''))
const tagId = computed(() => String(route.query.tagId ?? ''))
const categoryId = computed(() => String(route.query.categoryId ?? ''))
const pageNumber = computed(() => Math.max(1, Number(route.query.page) || 1))

const headerTitle = computed(() => {
  if (keyword.value) return `搜索「${keyword.value}」`
  if (filterName.value) return filterName.value
  return '文章列表'
})

function pageTarget(kw: string, tag: string, cat: string, searchId: string | null): PageReadyContext {
  if (kw) return { routeName: 'post-list', targetType: 'search', searchId }
  if (tag) return { routeName: 'post-list', targetType: 'tag', targetId: tag }
  if (cat) return { routeName: 'post-list', targetType: 'category', targetId: cat }
  return { routeName: 'post-list', targetType: 'list' }
}

async function load() {
  const seq = ++loadSeq
  const kw = keyword.value.trim()
  const page = pageNumber.value
  const tag = tagId.value
  const cat = categoryId.value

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
      ? await searchPosts(keyword.value, page, 12)
      : await getPosts({
          page,
          pageSize: 12,
          tagId: tag || undefined,
          categoryId: cat || undefined,
        })
    if (seq !== loadSeq || disposed) return
    result.value = res

    if (search && activeSearch === search) {
      const intent = search
      // 页面数据就绪先发 page_view（带 searchId），再上报一次 search_submit 并登记结果位次
      trackPageReady(pageTarget(kw, tag, cat, intent.searchId))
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
      trackPageReady(pageTarget(kw, tag, cat, null))
    }
  } catch {
    if (seq !== loadSeq || disposed) return
    result.value = null
    clearUrlSearchContext()
    trackPageReady(pageTarget(kw, tag, cat, null))
  } finally {
    if (seq === loadSeq) loading.value = false
  }
}

async function resolveFilterName() {
  filterName.value = ''
  try {
    if (tagId.value) {
      const tag = (await getTags()).find((t) => t.id === tagId.value)
      if (tag) filterName.value = `标签：${tag.name}`
    } else if (categoryId.value) {
      const cat = (await getCategories()).find((c) => c.id === categoryId.value)
      if (cat) filterName.value = `分类：${cat.name}`
    }
  } catch {
    /* 名称解析失败不阻塞列表 */
  }
}

function goPage(nextPage: number) {
  router.push({ query: { ...route.query, page: nextPage > 1 ? nextPage : undefined } })
}

const model = computed<PostListPageModel>(() => ({
  result: result.value,
  loading: loading.value,
  title: headerTitle.value,
  subtitle: result.value ? `共 ${result.value.total} 篇文章` : '',
  goPage,
}))

// 合并为一个 watcher：同一导航同时改变关键词与页码时只触发一次加载（避免双报）
watch([keyword, tagId, categoryId, pageNumber], (next, prev) => {
  if (next[0] !== prev[0] || next[1] !== prev[1] || next[2] !== prev[2]) {
    void resolveFilterName()
  }
  void load()
})

onMounted(() => {
  void resolveFilterName()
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
