<script setup lang="ts">
import { computed, onMounted, ref, useId } from 'vue'
import type { CategoryDto, TagDto } from '@/types'
import { normalizeSlug, slugInputError } from '@/utils/seo'
import {
  filterAndSortTaxonomies,
  type TaxonomyCountFilter,
  type TaxonomySort,
} from '@/utils/taxonomyFilters'

/** 分类与标签的字段/接口完全一致，只有文案与端点不同，因此共用一套管理 UI */
type TaxonomyKind = 'category' | 'tag'
type TaxonomyItem = CategoryDto | TagDto

const props = defineProps<{
  kind: TaxonomyKind
  /** 是否展示「文章数」列 */
  showPostCount?: boolean
  load: () => Promise<TaxonomyItem[]>
  /** slug 留空由后端自动生成 */
  create: (name: string, slug?: string) => Promise<TaxonomyItem>
  /** slug 留空保留原 slug；修改后旧公开地址不做 301 */
  update: (id: string, name: string, version: number, slug?: string) => Promise<TaxonomyItem>
  remove: (id: string, version: number) => Promise<null>
}>()

const items = ref<TaxonomyItem[]>([])
const loading = ref(false)
const busy = ref(false)
const errorMsg = ref('')
const okMsg = ref('')
/** 新增表单标题的 id：同一页面若渲染多个管理器也不会重复 */
const addTitleId = useId()

const newName = ref('')
const newSlug = ref('')
const editingId = ref<string | null>(null)
const editingName = ref('')
const editingSlug = ref('')

// ---------------------------------------------------------------- 筛选 / 排序
// 分类与标签接口都返回完整数组（无分页），筛选/排序全部走客户端纯函数；
// 这里只保存控件状态，列表由 filteredItems 派生，新增/编辑后重新 load 会自动重算。
const query = ref('')
const countFilter = ref<TaxonomyCountFilter>('all')
const sort = ref<TaxonomySort>('default')

const filteredItems = computed(() =>
  filterAndSortTaxonomies(items.value, {
    query: query.value,
    // showPostCount 关闭时不提供文章数筛选：强制按 all 处理
    count: props.showPostCount ? countFilter.value : 'all',
    sort: sort.value,
  }),
)

const hasActiveFilters = computed(
  () =>
    query.value.trim() !== '' ||
    (props.showPostCount && countFilter.value !== 'all') ||
    sort.value !== 'default',
)

function resetFilters() {
  query.value = ''
  countFilter.value = 'all'
  sort.value = 'default'
}

function label(_singular = false) {
  return props.kind === 'category' ? '分类' : '标签'
}

async function load() {
  loading.value = true
  errorMsg.value = ''
  try {
    items.value = await props.load()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '加载失败'
  } finally {
    loading.value = false
  }
}

onMounted(load)

async function onCreate() {
  const name = newName.value.trim()
  if (!name) {
    errorMsg.value = `请填写${label(true)}名称`
    return
  }
  const slug = normalizeSlug(newSlug.value)
  const slugError = slugInputError(newSlug.value)
  if (slugError) {
    errorMsg.value = slugError
    return
  }

  busy.value = true
  errorMsg.value = ''
  okMsg.value = ''
  try {
    await props.create(name, slug || undefined)
    newName.value = ''
    newSlug.value = ''
    okMsg.value = '已新增'
    await load()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '新增失败'
  } finally {
    busy.value = false
  }
}

function startEdit(item: TaxonomyItem) {
  editingId.value = item.id
  editingName.value = item.name
  editingSlug.value = item.slug ?? ''
  errorMsg.value = ''
  okMsg.value = ''
}

function cancelEdit() {
  editingId.value = null
  editingName.value = ''
  editingSlug.value = ''
}

async function saveEdit(item: TaxonomyItem) {
  const name = editingName.value.trim()
  if (!name) {
    errorMsg.value = `请填写${label(true)}名称`
    return
  }
  const slugError = slugInputError(editingSlug.value)
  if (slugError) {
    errorMsg.value = slugError
    return
  }
  // 编辑时留空 = 保留当前 slug（不自动改写已有地址）；与后端 Null/空白语义一致
  const slug = normalizeSlug(editingSlug.value) || item.slug || ''
  if (name === item.name && slug === (item.slug ?? '')) {
    cancelEdit()
    return
  }

  busy.value = true
  errorMsg.value = ''
  okMsg.value = ''
  try {
    await props.update(item.id, name, item.version, slug || undefined)
    okMsg.value = '已保存'
    cancelEdit()
    await load()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '保存失败'
  } finally {
    busy.value = false
  }
}

async function onDelete(item: TaxonomyItem) {
  const extra =
    props.kind === 'category'
      ? '该分类下文章的所属分类将被置空。'
      : '文章与该标签的关联会一并失效。'
  if (!window.confirm(`确认删除「${item.name}」？${extra}`)) return

  busy.value = true
  errorMsg.value = ''
  okMsg.value = ''
  try {
    await props.remove(item.id, item.version)
    okMsg.value = '已删除'
    await load()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '删除失败'
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <section class="taxonomy">
    <p v-if="errorMsg" class="banner banner-error" role="alert">{{ errorMsg }}</p>
    <p v-if="okMsg" class="banner banner-success" role="status">{{ okMsg }}</p>

    <!-- 新增表单：标题 + 名称/slug 成组，桌面同一行、窄屏堆叠；按钮靠底部与输入框对齐 -->
    <form class="add-card panel" :aria-labelledby="addTitleId" @submit.prevent="onCreate">
      <h2 :id="addTitleId" class="panel-title add-title">新增{{ label(false) }}</h2>
      <div class="add-grid">
        <label class="field add-field">
          <span class="field-label">名称 <em class="required">*</em></span>
          <input
            v-model="newName"
            class="input"
            maxlength="100"
            :placeholder="`例如「${kind === 'category' ? '后端' : 'Vue'}」`"
          />
        </label>
        <label class="field add-field">
          <span class="field-label">Slug <span class="add-optional">可选</span></span>
          <input
            v-model="newSlug"
            class="input slug-input"
            maxlength="200"
            autocomplete="off"
            spellcheck="false"
            placeholder="如 backend；留空自动生成"
          />
        </label>
        <button type="submit" class="btn btn-primary add-submit" :disabled="busy || !newName.trim()">
          新增{{ label(false) }}
        </button>
      </div>
      <p class="hint add-note">
        Slug 留空：新建由后端自动生成（DeepSeek，失败回退 {{
          kind === 'category' ? 'category-{短id}' : 'tag-{短id}'
        }}）；编辑留空保留当前地址。修改 slug 会改变公开链接，旧地址不做 301。
      </p>
    </form>

    <!-- 筛选区：位于新增表单与列表之间；搜索/文章数/排序全部在浏览器内完成 -->
    <div
      v-if="items.length"
      class="filters panel"
      :class="{ 'no-count': !showPostCount }"
      role="search"
      :aria-label="`筛选${label(false)}`"
    >
      <label class="field">
        <span class="field-label">搜索</span>
        <input
          v-model="query"
          class="input"
          type="search"
          autocomplete="off"
          :placeholder="`按名称或 slug 搜索${label(false)}`"
          :aria-label="`按名称或 slug 搜索${label(false)}`"
        />
      </label>
      <label v-if="showPostCount" class="field">
        <span class="field-label">文章数</span>
        <select v-model="countFilter" class="select">
          <option value="all">全部</option>
          <option value="withPosts">有文章</option>
          <option value="withoutPosts">暂无文章</option>
        </select>
      </label>
      <label class="field">
        <span class="field-label">排序</span>
        <select v-model="sort" class="select">
          <option value="default">默认顺序</option>
          <option value="postCountDesc">文章数从多到少</option>
          <option value="postCountAsc">文章数从少到多</option>
          <option value="nameAsc">名称 A→Z</option>
        </select>
      </label>
      <div class="filter-meta">
        <span class="hint filter-count">
          显示 {{ filteredItems.length }} / 共 {{ items.length }} 个{{ label(false) }}
        </span>
        <button
          type="button"
          class="btn btn-sm btn-ghost"
          :disabled="!hasActiveFilters"
          @click="resetFilters"
        >
          重置筛选
        </button>
      </div>
    </div>

    <div v-if="loading" class="empty">加载中...</div>

    <div
      v-else-if="items.length && filteredItems.length"
      class="list table"
      :class="{ 'no-count': !showPostCount }"
    >
      <div class="table-row table-head">
        <span>名称</span>
        <span>Slug</span>
        <span v-if="showPostCount">文章数</span>
        <span>版本</span>
        <span class="text-right">操作</span>
      </div>

      <div v-for="item in filteredItems" :key="item.id" class="table-row">
        <template v-if="editingId === item.id">
          <input
            v-model="editingName"
            class="input"
            maxlength="100"
            aria-label="编辑名称"
            @keyup.enter="saveEdit(item)"
            @keyup.esc="cancelEdit"
          />
          <input
            v-model="editingSlug"
            class="input slug-input"
            maxlength="200"
            autocomplete="off"
            spellcheck="false"
            placeholder="留空保留当前 slug"
            aria-label="编辑 Slug"
            @keyup.enter="saveEdit(item)"
            @keyup.esc="cancelEdit"
          />
          <span v-if="showPostCount" class="muted">{{ item.postCount }}</span>
          <span class="muted">v{{ item.version }}</span>
          <span class="text-right row-actions">
            <button class="link" :disabled="busy" @click="saveEdit(item)">保存</button>
            <button class="link link-muted" :disabled="busy" @click="cancelEdit">取消</button>
          </span>
        </template>

        <template v-else>
          <span class="name">{{ item.name }}</span>
          <span class="slug">{{ item.slug || '—' }}</span>
          <span v-if="showPostCount" class="muted">{{ item.postCount }} 篇</span>
          <span class="muted">v{{ item.version }}</span>
          <span class="text-right row-actions">
            <button class="link" :disabled="busy" @click="startEdit(item)">编辑</button>
            <button class="link link-danger" :disabled="busy" @click="onDelete(item)">删除</button>
          </span>
        </template>
      </div>
    </div>

    <!-- 有数据但被筛掉：区分「没有符合条件」与「还没有任何数据」 -->
    <div v-else-if="items.length" class="empty">
      <p>没有符合筛选条件的{{ label(false) }}</p>
      <button type="button" class="btn btn-ghost" @click="resetFilters">重置筛选</button>
    </div>

    <div v-else class="empty">还没有任何{{ label(false) }}</div>
  </section>
</template>

<style scoped>
.taxonomy {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  min-width: 0;
}

/* 新增表单卡片：宽度随容器自适应（不再限制 820px） */
.add-card {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  width: 100%;
  padding: var(--space-5);
}

.add-title {
  font: var(--text-h3);
  color: var(--text-strong);
}

.add-grid {
  display: grid;
  /* 名称 / Slug / 按钮：桌面同一行，label 在上、输入在下、按钮底部对齐 */
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr) auto;
  align-items: end;
  gap: var(--space-3);
}
.add-field {
  min-width: 0;
}
.add-optional {
  margin-left: var(--space-1);
  font-weight: 500;
  letter-spacing: 0;
  text-transform: none;
  color: var(--text-subtle);
}
.add-submit {
  align-self: end;
  white-space: nowrap;
}
.add-note {
  max-width: 92ch;
  line-height: 1.6;
}

/* ---------- 筛选区：与新增表单同风格；自适应换行，手机端单列不横向溢出 ---------- */
.filters {
  display: grid;
  grid-template-columns: minmax(0, 1.4fr) minmax(0, 1fr) minmax(0, 1fr) auto;
  align-items: end;
  gap: var(--space-3);
  padding: var(--space-4);
  min-width: 0;
}

.filters.no-count {
  grid-template-columns: minmax(0, 1.4fr) minmax(0, 1fr) auto;
}

.filters .field {
  min-width: 0;
}

.filter-meta {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: var(--space-3);
  flex-wrap: wrap;
  min-width: 0;
}

.filter-count {
  white-space: nowrap;
}

.empty .btn {
  margin-top: var(--space-3);
}

.list {
  overflow: hidden;
  min-width: 0;
}

.table-row {
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr) 96px 72px 128px;
}

.list.no-count .table-row {
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr) 72px 128px;
}

.name {
  color: var(--text-strong);
  font-weight: 600;
}

.slug {
  font-family: var(--font-mono);
  font-size: 13px;
  color: var(--text-muted);
  overflow-wrap: anywhere;
}

/* 窄屏：名称 / Slug / 按钮堆叠，按钮占满一行 */
@media (max-width: 720px) {
  .add-grid {
    grid-template-columns: 1fr;
  }
  .add-submit {
    width: 100%;
  }
}

@media (max-width: 1200px) {
  .filters,
  .filters.no-count {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  /* 搜索框单独占满一行，避免「搜索 + 计数+排序」挤成不均匀的两行 */
  .filters > .field:first-child {
    grid-column: 1 / -1;
  }
  .filter-meta {
    grid-column: 1 / -1;
    justify-content: space-between;
  }
}

@media (max-width: 720px) {
  .filters,
  .filters.no-count {
    grid-template-columns: minmax(0, 1fr);
  }
}

@media (max-width: 640px) {
  .table-head {
    display: none;
  }
  .table-row {
    grid-template-columns: 1fr;
    gap: var(--space-2);
  }
  .text-right {
    text-align: left;
  }
  .row-actions {
    justify-content: flex-start;
  }
}
</style>
