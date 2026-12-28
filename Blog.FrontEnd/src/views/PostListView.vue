<script setup lang="ts">
import { computed, onBeforeUnmount } from 'vue'
import { postListPath } from '@/utils/seo'
import {
  clearUrlSearchContext,
  createUuid,
  setUrlSearchContext,
  trackPageReady,
  trackSearchSubmit,
} from '@/utils/analytics'
import type { PageReadyContext } from '@/utils/analytics'
import { useThemePage, type PostListPageModel } from '@/ui'
import { normalizeKeywordQuery } from '@/ssr/routeKeys'
import { usePageData } from '@/composables/useCurrentPageEntry'
import { useClientReadyEffect } from '@/composables/useClientReadyEffect'
import type { PostListRouteData } from '@/ssr/types'

/**
 * 文章列表 / 搜索结果数据控制器：只按 `keyword` 与 `page` 读预取数据。
 *
 * 分类/标签筛选已迁移到各自的规范页；旧 `?categoryId=` / `?tagId=` 由路由守卫按 404 处理。
 * SSR 渲染阶段不执行任何埋点；浏览器 hydrate 后由本视图在数据就绪时上报一次 page_view，
 * 搜索结果另按同一个 searchId 上报一次 search_submit 并登记结果位次。
 */
const page = useThemePage('post-list')
const { route, entry, key, data, loading } = usePageData<PostListRouteData>()

const keyword = computed(() => normalizeKeywordQuery(route.query.keyword))

const headerTitle = computed(() => {
  if (keyword.value) return `搜索「${keyword.value}」`
  return '文章列表'
})

const subtitle = computed(() => {
  if (!data.value) return ''
  return `共 ${data.value.result.total} 篇文章`
})

const result = computed(() => data.value?.result ?? null)

function pageLink(nextPage: number) {
  return postListPath({ keyword: keyword.value || undefined, page: nextPage })
}

/**
 * URL 搜索（`/posts?keyword=`）的搜索意图：同一关键词翻页复用 searchId，只上报一次
 * search_submit；关键词变化才算新的搜索意图。只在客户端 mounted 之后运行。
 */
interface UrlSearchIntent {
  searchId: string
  keyword: string
  submitted: boolean
  resultCount: number
  positions: Record<string, number>
}

let activeSearch: UrlSearchIntent | null = null

function pageTarget(kw: string, searchId: string | null): PageReadyContext {
  if (kw) return { routeName: 'post-list', targetType: 'search', searchId }
  return { routeName: 'post-list', targetType: 'list' }
}

function reportPageReady() {
  if (entry.value?.status !== 'ok' || !data.value) {
    clearUrlSearchContext()
    activeSearch = null
    return
  }

  const kw = keyword.value
  const res = data.value.result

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
}

useClientReadyEffect(reportPageReady, () => [key.value, entry.value?.status])

onBeforeUnmount(() => {
  activeSearch = null
  clearUrlSearchContext()
})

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
