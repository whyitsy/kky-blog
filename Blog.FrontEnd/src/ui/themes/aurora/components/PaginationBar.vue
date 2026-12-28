<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'

/**
 * Aurora 公开站分页条：页码序列 1 … 当前±2 … 末页。
 * 视觉是主题专属的胶囊方块（后台紧凑分页见 foundation `.pager`）。
 *
 * 导航由 `RouterLink` 完成（渲染真实 `<a href>`，便于抓取；URL 与 page 参数
 * 由页面模型提供的 `pageLink` 生成，主题里不硬编码页面路径）。
 * `change` 事件只用于页面级附加行为（例如首页翻页后滚动到列表），不负责跳转。
 */
const props = defineProps<{
  page: number
  totalPages: number
  totalCount?: number
  /**
   * 只有一页时也渲染分页器（默认不渲染）。
   * 专栏等数据量可能远小于每页条数的页面用它在单页时也保留可见的分页入口。
   */
  showSinglePage?: boolean
  /** 第 N 页的规范链接（由页面模型生成，含 ?page=N） */
  pageLink: (page: number) => string
}>()

const emit = defineEmits<{ (e: 'change', page: number): void }>()

/** 页码序列：1 … 当前±2 … 末页 */
const pages = computed<(number | '...')[]>(() => {
  const total = props.totalPages
  if (total <= 7) return Array.from({ length: total }, (_, i) => i + 1)

  const current = props.page
  const set = new Set<number>([1, total, current - 1, current, current + 1])
  if (current <= 3) {
    set.add(2)
    set.add(3)
    set.add(4)
  }
  if (current >= total - 2) {
    set.add(total - 1)
    set.add(total - 2)
    set.add(total - 3)
  }

  const sorted = [...set].filter((p) => p >= 1 && p <= total).sort((a, b) => a - b)
  const result: (number | '...')[] = []
  let prev = 0
  for (const p of sorted) {
    if (prev && p - prev > 1) result.push('...')
    result.push(p)
    prev = p
  }
  return result
})

/** 点击链接时通知外层做附加行为；跳转本身由 RouterLink 处理 */
function notify(p: number) {
  if (p >= 1 && p <= props.totalPages && p !== props.page) emit('change', p)
}
</script>

<template>
  <nav
    v-if="totalPages > 1 || (showSinglePage && totalPages === 1)"
    class="pagination"
    aria-label="分页"
  >
    <RouterLink
      v-if="page > 1"
      :to="pageLink(page - 1)"
      class="page-btn"
      @click="notify(page - 1)"
    >
      上一页
    </RouterLink>
    <span v-else class="page-btn is-disabled" aria-disabled="true">上一页</span>

    <template v-for="(p, i) in pages" :key="i">
      <span v-if="p === '...'" class="page-ellipsis">…</span>
      <RouterLink
        v-else
        :to="pageLink(p)"
        class="page-btn page-num"
        :class="{ active: p === page }"
        :aria-current="p === page ? 'page' : undefined"
        @click="notify(p)"
      >
        {{ p }}
      </RouterLink>
    </template>

    <RouterLink
      v-if="page < totalPages"
      :to="pageLink(page + 1)"
      class="page-btn"
      @click="notify(page + 1)"
    >
      下一页
    </RouterLink>
    <span v-else class="page-btn is-disabled" aria-disabled="true">下一页</span>
  </nav>
</template>

<style scoped>
.pagination {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: var(--space-2);
  margin-top: var(--space-10);
  flex-wrap: wrap;
}

.page-btn {
  min-width: 38px;
  height: 38px;
  padding: 0 var(--space-3);
  display: inline-flex;
  align-items: center;
  justify-content: center;
  font-size: 15px;
  font-weight: 500;
  color: var(--text-muted);
  background: var(--bg-surface);
  border: 1px solid var(--border-subtle);
  border-radius: var(--radius-sm);
  transition: all var(--transition-fast);
}

.page-btn:hover:not(:disabled):not(.is-disabled):not(.active) {
  color: var(--text-strong);
  border-color: var(--border-default);
  transform: translateY(-1px);
}

.page-btn:disabled,
.page-btn.is-disabled {
  opacity: 0.4;
  cursor: not-allowed;
}

.page-btn.active {
  color: var(--text-on-brand);
  border: none;
  background: linear-gradient(
    135deg,
    var(--gradient-start),
    var(--gradient-mid),
    var(--gradient-end)
  );
  box-shadow: var(--glow-purple);
}

.page-ellipsis {
  color: var(--text-subtle);
  padding: 0 var(--space-1);
}
</style>
