<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import PostEditor from '@/components/admin/PostEditor.vue'
import { getPostDetailReadonly, updatePost } from '@/api/posts'
import type { PostDetailDto, PostPayload } from '@/types'

const route = useRoute()
const router = useRouter()

const post = ref<PostDetailDto | null>(null)
const loading = ref(true)
const saving = ref(false)
const errorMsg = ref('')

const postId = computed(() => String(route.params.id ?? ''))

async function load(id: string) {
  loading.value = true
  errorMsg.value = ''
  post.value = null
  try {
    // 编辑页用只读端点，不污染浏览量
    post.value = await getPostDetailReadonly(id)
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '加载失败'
  } finally {
    loading.value = false
  }
}

watch(
  postId,
  (id) => {
    if (id) load(id)
  },
  { immediate: true },
)

async function onSave(payload: PostPayload) {
  if (!post.value) return
  saving.value = true
  errorMsg.value = ''
  try {
    await updatePost(post.value.id, payload)
    router.push('/admin/posts')
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '保存失败'
  } finally {
    saving.value = false
  }
}

function onCancel() {
  router.push('/admin/posts')
}
</script>

<template>
  <section class="admin-edit">
    <p v-if="errorMsg" class="banner banner-error">{{ errorMsg }}</p>
    <div v-if="loading" class="empty">加载中...</div>
    <PostEditor
      v-else-if="post"
      mode="edit"
      :initial="post"
      :saving="saving"
      @save="onSave"
      @cancel="onCancel"
    />
  </section>
</template>

<style scoped>
.admin-edit {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  width: 100%;
  min-width: 0;
}
</style>
