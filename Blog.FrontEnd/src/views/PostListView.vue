<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { getPosts, searchPosts } from '@/api/posts'
import { postListPath } from '@/utils/seo'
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

const keyword = computed(() => String(route.query.keyword ?? '').trim())
const pageNumber = computed(() => Math.max(1, Number(route.query.page) || 1))

const headerTitle = computed(() => {
  if (keyword.value) return `搜索「${keyword.value}」`
  return '文章列表'
})

async function load() {
  loading.value = true
  try {
    if (keyword.value) {
      result.value = await searchPosts(keyword.value, pageNumber.value, 12)
    } else {
      result.value = await getPosts({
        page: pageNumber.value,
        pageSize: 12,
      })
    }
  } catch {
    result.value = null
  } finally {
    loading.value = false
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

watch([keyword, pageNumber], load)

onMounted(load)
</script>

<template>
  <component :is="page" v-if="page" :model="model" />
</template>
