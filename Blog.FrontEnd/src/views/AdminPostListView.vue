<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { RouterLink } from 'vue-router'
import { deletePost, getPostDetailReadonly, getPosts, publishPost } from '@/api/posts'
import { getCategories } from '@/api/categories'
import { getTags } from '@/api/tags'
import { getCollections } from '@/api/collections'
import { getAuthors } from '@/api/authors'
import PostListRowSkeleton from '@/ui/components/skeleton/PostListRowSkeleton.vue'
import {
  buildPostListQuery,
  createPostListFilters,
  hasActivePostFilters,
  type PostListFilterState,
} from '@/utils/postFilters'
import type {
  AuthorDto,
  CategoryDto,
  CollectionDto,
  PagedResult,
  PostListItemDto,
  TagDto,
} from '@/types'

const PAGE_SIZE = 20
/** 关键词输入防抖（毫秒）：停止输入后自动查询；按 Enter 立即查询 */
const KEYWORD_DEBOUNCE_MS = 300

const items = ref<PostListItemDto[]>([])
const total = ref(0)
const page = ref(1)
const totalPages = ref(1)
const loading = ref(false)
const errorMsg = ref('')
const busyId = ref<string | null>(null)
/** 移动端卡片展开状态（桌面端无意义） */
const expandedId = ref<string | null>(null)

// ---------------------------------------------------------------- 筛选状态
/** 已应用的筛选；下拉变更直接生效，关键词经防抖后才写入这里 */
const filters = reactive<PostListFilterState>(createPostListFilters())
/** 关键词输入框的即时值：与已应用值分开，避免每次按键都发请求 */
const keywordInput = ref('')
let keywordTimer: ReturnType<typeof setTimeout> | null = null

/** 筛选项（并发请求、各自容错；失败不阻塞文章列表） */
const categories = ref<CategoryDto[]>([])
const tags = ref<TagDto[]>([])
const collections = ref<CollectionDto[]>([])
const authors = ref<AuthorDto[]>([])
const optionsLoading = ref(false)
const optionsError = ref('')

const hasActiveFilters = computed(() => hasActivePostFilters(filters))
/** 输入框里还有未提交的关键词时，重置按钮也可用 */
const canResetFilters = computed(
  () => hasActiveFilters.value || keywordInput.value.trim() !== '',
)

/** 请求序号：只接受最后一次请求的响应，旧响应不能覆盖新筛选/新页码的结果 */
let requestSeq = 0

async function load(targetPage = page.value) {
  const seq = ++requestSeq
  loading.value = true
  errorMsg.value = ''
  try {
    const res: PagedResult<PostListItemDto> = await getPosts({
      ...buildPostListQuery(filters, { page: targetPage, pageSize: PAGE_SIZE }),
      // 后台列表始终在「含草稿」范围内查询；状态筛选只在该范围内收窄
      includeUnpublished: true,
    })
    if (seq !== requestSeq) return
    // 当前页因删除/筛选超出总页数（如删掉最后一页唯一一篇）时回退到最后一个有效页
    if (
      res.items.length === 0 &&
      targetPage > 1 &&
      res.totalPages > 0 &&
      targetPage > res.totalPages
    ) {
      await load(res.totalPages)
      return
    }
    items.value = res.items
    total.value = res.total
    page.value = res.page
    totalPages.value = res.totalPages || 1
  } catch (e) {
    // 旧请求的失败不能覆盖新请求的状态
    if (seq !== requestSeq) return
    errorMsg.value = e instanceof Error ? e.message : '加载失败'
  } finally {
    if (seq === requestSeq) loading.value = false
  }
}

/** 筛选变化：回到第 1 页（保留其余筛选） */
function loadFromFirstPage() {
  expandedId.value = null
  void load(1)
}

function clearKeywordTimer() {
  if (keywordTimer !== null) {
    clearTimeout(keywordTimer)
    keywordTimer = null
  }
}

/** 立即应用关键词（Enter / 清空 / 防抖到期） */
function applyKeywordNow() {
  clearKeywordTimer()
  const next = keywordInput.value.trim()
  if (next === filters.keyword) return
  filters.keyword = next
  loadFromFirstPage()
}

// 关键词防抖 300ms；清空时立即生效（不必等 300ms 才恢复全部结果）
watch(keywordInput, () => {
  if (keywordInput.value.trim() === '') {
    applyKeywordNow()
    return
  }
  clearKeywordTimer()
  keywordTimer = setTimeout(applyKeywordNow, KEYWORD_DEBOUNCE_MS)
})

onBeforeUnmount(clearKeywordTimer)

function resetFilters() {
  clearKeywordTimer()
  keywordInput.value = ''
  Object.assign(filters, createPostListFilters())
  loadFromFirstPage()
}

/** 并发加载四个筛选维度；某个失败只提示该维度，其余筛选与文章列表照常可用 */
async function loadOptions() {
  optionsLoading.value = true
  optionsError.value = ''
  try {
    const [categoryRes, tagRes, collectionRes, authorRes] = await Promise.allSettled([
      getCategories(),
      getTags(),
      // 后台仅 Admin 可进；includeUnpublished=true 以包含未发布专栏（选项完整性）
      getCollections(true),
      getAuthors(),
    ])
    const failed: string[] = []
    if (categoryRes.status === 'fulfilled') categories.value = categoryRes.value
    else failed.push('分类')
    if (tagRes.status === 'fulfilled') tags.value = tagRes.value
    else failed.push('标签')
    if (collectionRes.status === 'fulfilled') collections.value = collectionRes.value
    else failed.push('专栏')
    if (authorRes.status === 'fulfilled') authors.value = authorRes.value
    else failed.push('作者')
    if (failed.length) {
      optionsError.value = `部分筛选项加载失败（${failed.join('、')}），可重试；不影响文章列表与其余筛选。`
    }
  } finally {
    optionsLoading.value = false
  }
}

onMounted(() => {
  void loadOptions()
  void load(1)
})

function fmtDate(iso: string | null) {
  return iso ? iso.replace('T', ' ').slice(0, 16) : ''
}

function isDraft(p: PostListItemDto) {
  return !p.publishedAt
}

/** 兼容旧缓存里没有 collections 字段的 DTO（部署后缓存 TTL 内可能读到旧结构） */
function collectionsOf(p: PostListItemDto) {
  return p.collections ?? []
}

/** 说明：文章详情接口每次调用会累计浏览量，管理端仅用它取 version 做乐观锁 */
async function withVersion<T>(p: PostListItemDto, fn: (version: number) => Promise<T>) {
  busyId.value = p.id
  errorMsg.value = ''
  try {
    // 用只读端点取 version，避免「取一次就 +1」污染浏览量
    const detail = await getPostDetailReadonly(p.id)
    await fn(detail.version)
    // 保持当前筛选与页码刷新；若当前页被删空，load 内会回退到最后一个有效页
    await load()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '操作失败'
  } finally {
    busyId.value = null
  }
}

function togglePublish(p: PostListItemDto) {
  return withVersion(p, (version) => publishPost(p.id, version, isDraft(p)))
}

function confirmDelete(p: PostListItemDto) {
  if (!window.confirm(`确认删除「${p.title}」？此为软删除，文章将不再出现在任何列表。`)) return
  return withVersion(p, (version) => deletePost(p.id, version))
}

function toggleExpand(p: PostListItemDto) {
  expandedId.value = expandedId.value === p.id ? null : p.id
}

const hasAny = computed(() => items.value.length > 0)
const canPrev = computed(() => page.value > 1)
const canNext = computed(() => page.value < totalPages.value)
</script>

<template>
  <section class="admin-posts">
    <div class="toolbar">
      <span class="toolbar-info">
        <template v-if="hasActiveFilters">筛选结果：共 {{ total }} 篇（含草稿）</template>
        <template v-else>共 {{ total }} 篇（含草稿）</template>
      </span>
      <RouterLink to="/admin/posts/new" class="btn btn-primary">+ 新建文章</RouterLink>
    </div>

    <!-- 筛选区：全部走服务端（关键词防抖 300ms + Enter 立即查询；下拉变更立即回到第 1 页） -->
    <form class="filters panel" role="search" aria-label="文章筛选" @submit.prevent="applyKeywordNow">
      <label class="field filter-keyword">
        <span class="field-label">关键词</span>
        <input
          v-model="keywordInput"
          class="input"
          type="search"
          name="keyword"
          placeholder="搜索标题、摘要或正文"
          autocomplete="off"
          aria-label="关键词（标题、摘要、正文）"
        />
      </label>
      <label class="field">
        <span class="field-label">状态</span>
        <select
          v-model="filters.status"
          class="select"
          aria-label="发布状态筛选"
          @change="loadFromFirstPage"
        >
          <option value="">全部</option>
          <option value="published">已发布</option>
          <option value="draft">草稿</option>
        </select>
      </label>
      <label class="field">
        <span class="field-label">分类</span>
        <select
          v-model="filters.categoryId"
          class="select"
          aria-label="分类筛选"
          @change="loadFromFirstPage"
        >
          <option value="">全部分类</option>
          <option v-for="c in categories" :key="c.id" :value="c.id">{{ c.name }}</option>
        </select>
      </label>
      <label class="field">
        <span class="field-label">标签</span>
        <select
          v-model="filters.tagId"
          class="select"
          aria-label="标签筛选"
          @change="loadFromFirstPage"
        >
          <option value="">全部标签</option>
          <option v-for="t in tags" :key="t.id" :value="t.id">{{ t.name }}</option>
        </select>
      </label>
      <label class="field">
        <span class="field-label">专栏</span>
        <select
          v-model="filters.collectionId"
          class="select"
          aria-label="专栏筛选"
          @change="loadFromFirstPage"
        >
          <option value="">全部专栏</option>
          <option v-for="c in collections" :key="c.id" :value="c.id">
            {{ c.title }}{{ c.isPublished ? '' : '（未发布）' }}
          </option>
        </select>
      </label>
      <label class="field">
        <span class="field-label">作者</span>
        <select
          v-model="filters.authorId"
          class="select"
          aria-label="作者筛选"
          @change="loadFromFirstPage"
        >
          <option value="">全部作者</option>
          <option v-for="a in authors" :key="a.id" :value="a.id">{{ a.name }}</option>
        </select>
      </label>
      <div class="filter-actions">
        <button type="submit" class="btn btn-sm btn-ghost">搜索</button>
        <button
          type="button"
          class="btn btn-sm btn-ghost"
          :disabled="!canResetFilters"
          @click="resetFilters"
        >
          重置筛选
        </button>
      </div>
    </form>

    <p v-if="optionsError" class="banner banner-error filter-options-error" role="alert">
      {{ optionsError }}
      <button type="button" class="link" :disabled="optionsLoading" @click="loadOptions">
        重试
      </button>
    </p>

    <p v-if="errorMsg" class="banner banner-error">{{ errorMsg }}</p>

    <PostListRowSkeleton v-if="loading" :rows="6" :columns="7" />

    <div v-else-if="hasAny" class="table">
      <div class="table-row table-head">
        <span class="col-title">标题</span>
        <span class="col-cat">分类</span>
        <span class="col-collection">专栏</span>
        <span class="col-tag">标签</span>
        <span class="col-status">状态</span>
        <span class="col-time">时间</span>
        <span class="col-act">操作</span>
      </div>

      <div
        v-for="p in items"
        :key="p.id"
        class="table-row"
        :class="{ expanded: expandedId === p.id }"
      >
        <span class="col-title" :data-label="'标题'" :title="p.title" @click="toggleExpand(p)">
          <span class="title-text">{{ p.title }}</span>
          <button class="link expand-btn" :aria-expanded="expandedId === p.id" @click.stop="toggleExpand(p)">
            {{ expandedId === p.id ? '收起' : '详情' }}
          </button>
        </span>

        <span class="col-cat" data-label="分类">{{ p.categoryName || '—' }}</span>

        <span class="col-collection" data-label="专栏">
          <span
            v-for="c in collectionsOf(p)"
            :key="c.id"
            class="collection-badge"
            :title="c.title"
          >
            {{ c.title }}
          </span>
          <span v-if="!collectionsOf(p).length" class="muted">—</span>
        </span>

        <span class="col-tag" data-label="标签">
          <span v-for="t in p.tags" :key="t.id" class="tag-badge">{{ t.name }}</span>
          <span v-if="!p.tags.length" class="muted">—</span>
        </span>

        <span class="col-status" data-label="状态">
          <span v-if="isDraft(p)" class="badge badge-pill badge-warning">草稿</span>
          <span v-else class="badge badge-pill badge-success">已发布</span>
        </span>

        <span class="col-time muted" data-label="时间">
          {{ fmtDate(p.publishedAt) || '未发布' }}
        </span>

        <span class="col-act row-actions" data-label="操作">
          <RouterLink class="link" :to="`/admin/posts/${p.id}/edit`">编辑</RouterLink>
          <button class="link" :disabled="busyId === p.id" @click="togglePublish(p)">
            {{ isDraft(p) ? '发布' : '下架' }}
          </button>
          <button class="link link-danger" :disabled="busyId === p.id" @click="confirmDelete(p)">删除</button>
        </span>
      </div>
    </div>

    <!-- 有文章但被筛掉：区分「没有符合筛选条件」与「还没有任何文章」 -->
    <div v-else-if="hasActiveFilters" class="empty">
      <p>没有符合筛选条件的文章</p>
      <button type="button" class="btn btn-ghost" @click="resetFilters">重置筛选</button>
    </div>

    <div v-else class="empty">
      <p>还没有任何文章</p>
      <RouterLink to="/admin/posts/new" class="btn btn-primary">写第一篇</RouterLink>
    </div>

    <nav v-if="hasAny && totalPages > 1" class="pager">
      <button class="btn btn-ghost" :disabled="!canPrev || loading" @click="load(page - 1)">上一页</button>
      <span class="pager-info">第 {{ page }} / {{ totalPages }} 页</span>
      <button class="btn btn-ghost" :disabled="!canNext || loading" @click="load(page + 1)">下一页</button>
    </nav>
  </section>
</template>

<style scoped>
.admin-posts {
  display: flex;
  flex-direction: column;
}

/* ---------- 筛选区：宽屏一排，中等宽度 4 列，手机单列（不横向溢出） ---------- */
.filters {
  display: grid;
  grid-template-columns: minmax(0, 1.6fr) repeat(5, minmax(0, 1fr)) auto;
  align-items: end;
  gap: var(--space-3);
  min-width: 0;
  padding: var(--space-4);
  margin-bottom: var(--space-4);
}

.filters .field {
  min-width: 0;
}

.filter-actions {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: var(--space-2);
  flex-wrap: wrap;
  min-width: 0;
}

.filter-options-error {
  margin-bottom: var(--space-4);
}

@media (max-width: 1280px) {
  .filters {
    grid-template-columns: repeat(4, minmax(0, 1fr));
  }
  .filter-keyword {
    grid-column: span 2;
  }
  .filter-actions {
    grid-column: 1 / -1;
  }
}

@media (max-width: 720px) {
  .filters {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  .filter-keyword {
    grid-column: 1 / -1;
  }
  .filter-actions {
    justify-content: flex-start;
  }
}

@media (max-width: 480px) {
  .filters {
    grid-template-columns: minmax(0, 1fr);
  }
  .filter-keyword {
    grid-column: auto;
  }
  .filter-actions .btn {
    flex: 1 1 auto;
  }
}

.table-row {
  grid-template-columns: minmax(0, 2fr) 1fr minmax(0, 1fr) minmax(0, 1.4fr) 76px 132px 148px;
}

.col-title {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  min-width: 0;
  color: var(--text-strong);
  font-weight: 600;
}
.title-text {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
/* 展开按钮只在窄屏出现（桌面端整行信息已可见） */
.expand-btn {
  display: none;
}

.col-tag,
.col-collection {
  display: flex;
  gap: var(--space-1);
  flex-wrap: wrap;
}

.col-collection .collection-badge {
  max-width: 160px;
  overflow: hidden;
  text-overflow: ellipsis;
}

.col-time {
  white-space: nowrap;
}

.empty .btn {
  margin-top: var(--space-4);
}

/* ---------- 窄屏：表格退化为带字段标签的卡片，避免「草稿 / 生活」失去上下文 ---------- */
@media (max-width: 880px) {
  .table-head {
    display: none;
  }
  .table-row {
    grid-template-columns: minmax(0, 1fr) auto;
    gap: var(--space-2) var(--space-4);
    padding: var(--space-4);
  }
  .col-title {
    grid-column: 1 / -1;
    font: var(--text-body);
  }
  .expand-btn {
    display: inline;
  }
  /* 默认只显示标题 + 状态，展开后显示其余字段 */
  .col-cat,
  .col-collection,
  .col-tag,
  .col-time {
    display: none;
  }
  .table-row.expanded .col-cat,
  .table-row.expanded .col-collection,
  .table-row.expanded .col-tag,
  .table-row.expanded .col-time {
    display: flex;
    grid-column: 1 / -1;
    align-items: center;
    justify-content: flex-start;
    gap: var(--space-2);
  }

  .col-cat::before,
  .col-collection::before,
  .col-tag::before,
  .col-time::before {
    flex-shrink: 0;
    width: 48px;
  }
  .col-cat::before {
    content: '分类';
  }
  .col-collection::before {
    content: '专栏';
  }
  .col-tag::before {
    content: '标签';
  }
  .col-time::before {
    content: '时间';
  }

  .col-status {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: var(--space-2);
    grid-column: 1 / -1;
    grid-row: 1;
  }
  .col-status .badge {
    margin-left: auto;
  }
  .col-act {
    grid-column: 1 / -1;
    justify-content: flex-start;
    padding-top: var(--space-2);
    border-top: 1px dashed var(--border-subtle);
    margin-top: var(--space-1);
  }
}
</style>
