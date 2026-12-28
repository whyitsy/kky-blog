<script setup lang="ts">
/**
 * 通用空态（仓库原先没有 EmptyState，按方案 §6.2 新建）。
 * 用于图表无数据、列表为空、历史不足等场景；不把“无数据”伪装成 0 趋势。
 */
withDefaults(
  defineProps<{
    icon?: string
    title?: string
    text?: string
    compact?: boolean
  }>(),
  { icon: '📊', title: '暂无数据', text: '', compact: false },
)
</script>

<template>
  <div class="chart-empty" :class="{ 'is-compact': compact }" role="status">
    <div class="chart-empty-icon" aria-hidden="true">{{ icon }}</div>
    <p class="chart-empty-title">{{ title }}</p>
    <p v-if="text" class="chart-empty-text">{{ text }}</p>
  </div>
</template>

<style scoped>
.chart-empty {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: var(--space-2);
  padding: var(--space-8) var(--space-4);
  text-align: center;
  border: 1px dashed var(--border-subtle);
  border-radius: var(--radius-md);
  background: color-mix(in srgb, var(--bg-raised) 40%, transparent);
  color: var(--text-muted);
}

.chart-empty.is-compact {
  padding: var(--space-4);
}

.chart-empty-icon {
  font-size: 26px;
  line-height: 1;
  opacity: 0.9;
}

.chart-empty-title {
  margin: 0;
  font: var(--text-body-sm);
  font-weight: 600;
  color: var(--text-default);
}

.chart-empty-text {
  margin: 0;
  max-width: 46ch;
  font: var(--text-caption);
  color: var(--text-subtle);
  line-height: 1.7;
}
</style>
