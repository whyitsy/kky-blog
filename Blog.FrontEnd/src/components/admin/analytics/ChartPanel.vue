<script setup lang="ts">
/**
 * 看板图表面板：标题 + 口径说明 tooltip + 图/表切换 + 加载骨架 / 空态 / 错误重试。
 * 错误时若已有旧数据则保留旧数据并在上方显示错误条；无数据时才显示整块错误态。
 */
import { computed, ref, useSlots, watch } from 'vue'
import ChartEmptyState from './ChartEmptyState.vue'

const props = withDefaults(
  defineProps<{
    title: string
    /** 口径说明（tooltip 文本，同时作为读屏标签） */
    hint?: string
    loading?: boolean
    error?: string
    empty?: boolean
    emptyTitle?: string
    emptyText?: string
    emptyIcon?: string
    /** 是否已有可用数据（决定加载时显示骨架还是保留旧图） */
    hasData?: boolean
    defaultView?: 'chart' | 'table'
    tableAvailable?: boolean
  }>(),
  {
    hint: '',
    loading: false,
    error: '',
    empty: false,
    emptyTitle: '暂无数据',
    emptyText: '',
    emptyIcon: '📊',
    hasData: true,
    defaultView: 'chart',
    tableAvailable: false,
  },
)

const emit = defineEmits<{ (e: 'retry'): void }>()
const slots = useSlots()

const view = ref<'chart' | 'table'>(props.defaultView)
const userPickedView = ref(false)

watch(
  () => props.defaultView,
  (next) => {
    if (!userPickedView.value) view.value = next
  },
)

function setView(next: 'chart' | 'table'): void {
  userPickedView.value = true
  view.value = next
}

const canTable = computed(() => props.tableAvailable || Boolean(slots.table))
const refreshing = computed(() => props.loading && props.hasData)
const showSkeleton = computed(() => props.loading && !props.hasData && !props.error)
const showErrorOnly = computed(() => Boolean(props.error) && !props.hasData)
const showEmpty = computed(() => !showSkeleton.value && !showErrorOnly.value && props.empty)
</script>

<template>
  <section class="chart-panel panel">
    <header class="chart-panel-head">
      <div class="chart-panel-title-wrap">
        <h3 class="chart-panel-title">{{ title }}</h3>
        <span
          v-if="hint"
          class="chart-hint"
          tabindex="0"
          role="note"
          :aria-label="`口径说明：${hint}`"
        >
          <span class="chart-hint-icon" aria-hidden="true">ⓘ</span>
          <span class="chart-hint-label">口径</span>
          <span class="chart-hint-pop" role="tooltip">{{ hint }}</span>
        </span>
      </div>
      <div class="chart-panel-actions">
        <span v-if="refreshing" class="chart-refreshing" role="status">刷新中…</span>
        <slot name="actions" />
        <div
          v-if="canTable && !showSkeleton && !showErrorOnly && !showEmpty"
          class="chart-view-toggle"
          role="group"
          aria-label="视图切换"
        >
          <button
            type="button"
            class="chart-toggle-btn"
            :class="{ active: view === 'chart' }"
            :aria-pressed="view === 'chart'"
            @click="setView('chart')"
          >
            图表
          </button>
          <button
            type="button"
            class="chart-toggle-btn"
            :class="{ active: view === 'table' }"
            :aria-pressed="view === 'table'"
            @click="setView('table')"
          >
            表格
          </button>
        </div>
      </div>
    </header>

    <Transition name="panel-state" mode="out-in">
      <div v-if="showErrorOnly" key="error" class="chart-panel-state">
        <ChartEmptyState icon="⚠️" title="加载失败" :text="error" />
        <button type="button" class="btn btn-ghost btn-sm" @click="emit('retry')">重试</button>
      </div>

      <div v-else-if="showSkeleton" key="skeleton" class="chart-panel-skeleton" aria-hidden="true">
        <span class="chart-skeleton-line shimmer" />
        <span class="chart-skeleton-block shimmer" />
      </div>

      <div v-else-if="showEmpty" key="empty" class="chart-panel-state">
        <ChartEmptyState :icon="emptyIcon" :title="emptyTitle" :text="emptyText" />
      </div>

      <div v-else key="content" class="chart-panel-content">
        <div v-if="error" class="chart-panel-error" role="alert">
          <span class="chart-panel-error-text">{{ error }}</span>
          <button type="button" class="btn btn-ghost btn-sm" @click="emit('retry')">重试</button>
        </div>

        <!-- 图表/表格切换：淡入 + 轻微位移；切回图表时重新挂载 ECharts 并重新测量尺寸 -->
        <Transition name="panel-swap" mode="out-in">
          <div v-if="view === 'table' && canTable" key="table" class="chart-panel-table">
            <slot name="table" />
          </div>
          <div v-else key="chart" class="chart-panel-body">
            <slot />
          </div>
        </Transition>
      </div>
    </Transition>
  </section>
</template>

<style scoped>
.chart-panel {
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}

.chart-panel-head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: var(--space-3);
  flex-wrap: wrap;
}

.chart-panel-title-wrap {
  position: relative;
  display: flex;
  align-items: center;
  gap: var(--space-2);
  flex-wrap: wrap;
  min-width: 0;
}

.chart-panel-title {
  margin: 0;
  font: var(--text-body-sm);
  font-weight: 700;
  color: var(--text-strong);
}

.chart-hint {
  position: static;
  display: inline-flex;
  align-items: center;
  gap: 2px;
  padding: 1px 6px;
  border: 1px solid var(--border-subtle);
  border-radius: 999px;
  font: var(--text-caption);
  color: var(--text-subtle);
  cursor: help;
  outline: none;
}
.chart-hint:hover,
.chart-hint:focus-visible {
  color: var(--brand-500);
  border-color: var(--brand-500);
}
.chart-hint-label {
  font-size: 11px;
}
.chart-hint-pop {
  position: absolute;
  top: calc(100% + 6px);
  left: 0;
  z-index: 20;
  display: none;
  width: max-content;
  max-width: min(300px, calc(100vw - 48px));
  padding: var(--space-3);
  border: 1px solid var(--border-default);
  border-radius: var(--radius-sm);
  background: var(--bg-raised);
  color: var(--text-default);
  font: var(--text-caption);
  font-weight: 400;
  letter-spacing: 0;
  text-transform: none;
  line-height: 1.6;
  box-shadow: var(--shadow-md);
}
.chart-hint:hover .chart-hint-pop,
.chart-hint:focus-visible .chart-hint-pop,
.chart-hint:focus-within .chart-hint-pop {
  display: block;
}

.chart-panel-actions {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  flex-wrap: wrap;
  margin-left: auto;
}

.chart-refreshing {
  font: var(--text-caption);
  color: var(--text-subtle);
}

.chart-view-toggle {
  display: inline-flex;
  border: 1px solid var(--border-default);
  border-radius: 999px;
  padding: 2px;
  background: var(--bg-raised);
}
.chart-toggle-btn {
  padding: 2px 10px;
  border: none;
  border-radius: 999px;
  background: transparent;
  font: var(--text-caption);
  color: var(--text-muted);
  cursor: pointer;
}
.chart-toggle-btn.active {
  background: color-mix(in srgb, var(--brand-500) 16%, transparent);
  color: var(--brand-500);
  font-weight: 600;
}

.chart-panel-error {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-3);
  flex-wrap: wrap;
  padding: var(--space-2) var(--space-3);
  border: 1px solid color-mix(in srgb, var(--status-danger) 35%, transparent);
  border-radius: var(--radius-sm);
  background: color-mix(in srgb, var(--status-danger) 10%, transparent);
  color: var(--status-danger);
  font: var(--text-caption);
}
.chart-panel-error-text {
  overflow-wrap: anywhere;
}

.chart-panel-state {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: var(--space-3);
}

.chart-panel-skeleton {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  padding: var(--space-3) 0;
}
.chart-skeleton-line {
  height: 12px;
  width: 40%;
  border-radius: 999px;
  background: var(--bg-raised);
}
.chart-skeleton-block {
  height: 220px;
  border-radius: var(--radius-md);
  background: var(--bg-raised);
}

.chart-panel-body,
.chart-panel-table {
  min-width: 0;
}

.chart-panel-table {
  overflow-x: auto;
}

.chart-panel-content {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  min-width: 0;
}

/* 骨架/空态/错误态/内容之间，以及图表与表格之间：只动 opacity + 轻微位移，避免布局抖动 */
.panel-state-enter-active,
.panel-swap-enter-active {
  transition:
    opacity 240ms ease,
    transform 240ms var(--ease-out-expo);
}
.panel-state-leave-active,
.panel-swap-leave-active {
  transition:
    opacity 140ms ease,
    transform 140ms ease;
}
.panel-state-enter-from,
.panel-swap-enter-from {
  opacity: 0;
  transform: translateY(6px);
}
.panel-state-leave-to,
.panel-swap-leave-to {
  opacity: 0;
  transform: translateY(-4px);
}

@media (prefers-reduced-motion: reduce) {
  .panel-state-enter-active,
  .panel-state-leave-active,
  .panel-swap-enter-active,
  .panel-swap-leave-active {
    transition: none;
  }
  .panel-state-enter-from,
  .panel-state-leave-to,
  .panel-swap-enter-from,
  .panel-swap-leave-to {
    transform: none;
  }
}
</style>
