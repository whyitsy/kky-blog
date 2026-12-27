<script setup lang="ts">
import { onMounted, ref } from 'vue'
import type { CategoryDto, TagDto } from '@/types'
import { normalizeSlug, slugInputError } from '@/utils/seo'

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

const newName = ref('')
const newSlug = ref('')
const editingId = ref<string | null>(null)
const editingName = ref('')
const editingSlug = ref('')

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
    <p v-if="errorMsg" class="banner banner-error">{{ errorMsg }}</p>
    <p v-if="okMsg" class="banner banner-success">{{ okMsg }}</p>

    <form class="add-bar panel" @submit.prevent="onCreate">
      <input
        v-model="newName"
        class="input"
        maxlength="100"
        :placeholder="`新增${label(true)}，例如「${kind === 'category' ? '后端' : 'Vue'}」`"
      />
      <input
        v-model="newSlug"
        class="input slug-input"
        maxlength="200"
        autocomplete="off"
        spellcheck="false"
        placeholder="slug（可选，留空自动生成）"
      />
      <button type="submit" class="btn btn-primary" :disabled="busy || !newName.trim()">新增</button>
    </form>
    <p class="hint">
      Slug 留空：新建由后端自动生成（DeepSeek，失败回退 {{
        kind === 'category' ? 'category-{短id}' : 'tag-{短id}'
      }}）；编辑留空保留当前地址。修改 slug 会改变公开链接，旧地址不做 301。
    </p>

    <div v-if="loading" class="empty">加载中...</div>

    <div v-else-if="items.length" class="list table" :class="{ 'no-count': !showPostCount }">
      <div class="table-row table-head">
        <span>名称</span>
        <span>Slug</span>
        <span v-if="showPostCount">文章数</span>
        <span>版本</span>
        <span class="text-right">操作</span>
      </div>

      <div v-for="item in items" :key="item.id" class="table-row">
        <template v-if="editingId === item.id">
          <input
            v-model="editingName"
            class="input"
            maxlength="100"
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

    <div v-else class="empty">还没有任何{{ label(false) }}</div>
  </section>
</template>

<style scoped>
.taxonomy {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}

.add-bar {
  display: flex;
  gap: var(--space-3);
  padding: var(--space-4);
  max-width: 820px;
  flex-wrap: wrap;
}

/* 按钮不要被 flex 压缩变窄 */
.add-bar .btn {
  flex: 0 0 auto;
}

.add-bar .slug-input {
  flex: 1 1 220px;
  min-width: 0;
}

.list {
  overflow: hidden;
  max-width: 960px;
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
