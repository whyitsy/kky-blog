<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { getCategoryBySlug } from '@/api/categories'
import { getTagBySlug } from '@/api/tags'
import { getPosts } from '@/api/posts'
import { isNotFoundError } from '@/api/http'
import { categoryPath, tagPath, taxonomyPagePath } from '@/utils/seo'
import { trackPageReady } from '@/utils/analytics'
import type { PageReadyContext } from '@/utils/analytics'
import type { CategoryDto, PagedResult, PostListItemDto, TagDto } from '@/types'
import { useThemePage, type PostListPageModel } from '@/ui'

/**
 * 分类 / 标签详情数据控制器（`/categories/{slug}`、`/tags/{slug}`）。
 *
 * 先按 slug 取 taxonomy（`GET /api/categories|tags/by-slug/{slug}`），
 * 再用 taxonomy.id 到现有列表接口按 `categoryId` / `tagId` 取该分类/标签的已发布文章分页。
 * 复用主题的 `post-list` 页面模型：标题展示分类/标签名称，副标题展示文章数，分页参数保持在 query。
 * 分类/标签不存在时后端返回 404，这里按「未找到」呈现，不暴露内部错误信息。
 */
const route = useRoute()
const page = useThemePage('post-list')

type TaxonomyKind = 'category' | 'tag'
type TaxonomyDto = CategoryDto | TagDto

const kind = computed<TaxonomyKind>(() => (route.name === 'tag-detail' ? 'tag' : 'category'))
const slug = computed(() => String(route.params.slug ?? ''))
const pageNumber = computed(() => Math.max(1, Number(route.query.page) || 1))

const taxonomy = ref<TaxonomyDto | null>(null)
const result = ref<PagedResult<PostListItemDto> | null>(null)
const loading = ref(true)
const notFound = ref(false)
const loadFailed = ref(false)

/** 请求序号：快速切换分类/标签或翻页时只认最后一次请求 */
let loadSeq = 0
/** 上一次加载的 taxonomy 标识；只有它变化时才清空已加载的 taxonomy */
let lastTaxonomyKey = ''
let disposed = false
/** 本次加载成功后的埋点上下文；在 loading 落定后统一上报 page_view */
let readyContext: PageReadyContext | null = null

const kindLabel = computed(() => (kind.value === 'tag' ? '标签' : '分类'))
const basePath = computed(() =>
  kind.value === 'tag' ? tagPath(slug.value) : categoryPath(slug.value),
)

const headerTitle = computed(() => {
  if (notFound.value) return `${kindLabel.value}不存在`
  if (taxonomy.value) return `${kindLabel.value}：${taxonomy.value.name}`
  return kindLabel.value
})

const subtitle = computed(() => {
  if (loading.value) return ''
  if (notFound.value) return `该${kindLabel.value}可能已被删除，或尚未发布。`
  if (loadFailed.value) return '加载失败，请稍后重试。'
  return result.value ? `共 ${result.value.total} 篇文章` : ''
})

async function load() {
  const seq = ++loadSeq
  const currentKind = kind.value
  const currentSlug = slug.value
  readyContext = null
  loading.value = true
  notFound.value = false
  loadFailed.value = false
  result.value = null

  if (!currentSlug) {
    taxonomy.value = null
    notFound.value = true
    loading.value = false
    return
  }

  try {
    let item = taxonomy.value
    if (!item) {
      item =
        currentKind === 'tag'
          ? await getTagBySlug(currentSlug)
          : await getCategoryBySlug(currentSlug)
      if (seq !== loadSeq) return
      taxonomy.value = item
    }

    const res = await getPosts({
      page: pageNumber.value,
      pageSize: 12,
      ...(currentKind === 'tag' ? { tagId: item.id } : { categoryId: item.id }),
    })
    if (seq !== loadSeq) return
    result.value = res
    readyContext = {
      routeName: currentKind === 'tag' ? 'tag-detail' : 'category-detail',
      targetType: currentKind,
      targetId: item.id,
      targetSlug: currentSlug,
    }
  } catch (e) {
    if (seq !== loadSeq) return
    if (isNotFoundError(e)) {
      taxonomy.value = null
      result.value = null
      notFound.value = true
    } else {
      loadFailed.value = true
      console.error(`[taxonomy-detail] 加载${kindLabel.value}失败：`, e)
    }
  } finally {
    if (seq === loadSeq) {
      loading.value = false
      if (readyContext && !disposed) trackPageReady(readyContext)
    }
  }
}

/** 第 N 页链接：路径保持当前分类/标签，query 只带 page */
function pageLink(nextPage: number) {
  return taxonomyPagePath(basePath.value, nextPage)
}

const model = computed<PostListPageModel>(() => ({
  result: result.value,
  loading: loading.value,
  title: headerTitle.value,
  subtitle: subtitle.value,
  pageLink,
}))

watch(
  [kind, slug, pageNumber],
  () => {
    const taxonomyKey = `${kind.value}:${slug.value}`
    if (taxonomyKey !== lastTaxonomyKey) {
      lastTaxonomyKey = taxonomyKey
      taxonomy.value = null
    }
    void load()
  },
  { immediate: true },
)

onBeforeUnmount(() => {
  disposed = true
  loadSeq++
})
</script>

<template>
  <component :is="page" v-if="page" :model="model" />
</template>
