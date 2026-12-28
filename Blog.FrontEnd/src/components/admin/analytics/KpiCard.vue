<script setup lang="ts">
/**
 * KPI 卡：标题 + 大数值 + 环比（箭头 + 文字，颜色不单独承载语义）+ 口径 tooltip。
 * 样本不足/无数据时显示 — 与说明，不伪造 0% 或增长。
 */
import { computed } from 'vue'

type DeltaDirection = 'up' | 'down' | 'flat' | 'none'

const props = withDefaults(
  defineProps<{
    label: string
    value: string
    hint?: string
    /** 已格式化的环比（如 +12.3%）；未提供时不显示 */
    deltaText?: string
    deltaDirection?: DeltaDirection
    previousText?: string
    note?: string
    tone?: 'default' | 'brand' | 'success' | 'warning' | 'danger'
    loading?: boolean
    insufficient?: boolean
  }>(),
  {
    hint: '',
    deltaText: '',
    deltaDirection: 'none',
    previousText: '',
    note: '',
    tone: 'default',
    loading: false,
    insufficient: false,
  },
)

const arrow = computed(() => {
  if (props.deltaDirection === 'up') return '▲ '
  if (props.deltaDirection === 'down') return '▼ '
  return ''
})
</script>

<template>
  <article class="kpi-card card" :class="[`tone-${tone}`, { 'is-insufficient': insufficient }]">
    <header class="kpi-head">
      <span class="kpi-label">{{ label }}</span>
      <span
        v-if="hint"
        class="kpi-hint"
        tabindex="0"
        role="note"
        :aria-label="`口径说明：${hint}`"
      >
        ⓘ
        <span class="kpi-hint-pop" role="tooltip">{{ hint }}</span>
      </span>
    </header>

    <div class="kpi-value-row">
      <!-- 只在显示值变化时切换（key=value）；值未变化不重复动画，加载骨架到数值也柔和过渡 -->
      <Transition name="kpi-value" mode="out-in">
        <span v-if="loading" key="loading" class="kpi-skeleton shimmer" aria-hidden="true" />
        <span
          v-else
          :key="value"
          class="kpi-value"
          :aria-label="insufficient ? `${label}：样本不足` : `${label}：${value}`"
        >
          {{ value }}
        </span>
      </Transition>
    </div>

    <div v-if="!loading" class="kpi-foot">
      <span v-if="insufficient" class="kpi-note">样本不足，暂不显示</span>
      <template v-else>
        <span
          v-if="deltaText"
          class="kpi-delta"
          :class="`delta-${deltaDirection}`"
          :title="previousText || undefined"
        >
          <span aria-hidden="true">{{ arrow }}</span>{{ deltaText }}
        </span>
        <span v-if="previousText" class="kpi-previous">{{ previousText }}</span>
        <span v-if="note" class="kpi-note">{{ note }}</span>
      </template>
    </div>
  </article>
</template>

<style scoped>
.kpi-card {
  position: relative;
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  padding: var(--space-4);
  min-width: 0;
  transition: none;
}

.kpi-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-2);
}

.kpi-label {
  font: var(--text-caption);
  font-weight: 600;
  letter-spacing: 0.5px;
  color: var(--text-muted);
}

.kpi-hint {
  position: static;
  flex-shrink: 0;
  border: none;
  background: transparent;
  padding: 0 2px;
  font-size: 13px;
  color: var(--text-subtle);
  cursor: help;
  outline: none;
}
.kpi-hint:hover,
.kpi-hint:focus-visible {
  color: var(--brand-500);
}
.kpi-hint-pop {
  position: absolute;
  top: 34px;
  right: 8px;
  z-index: 20;
  display: none;
  width: max-content;
  max-width: min(300px, calc(100vw - 32px));
  padding: var(--space-3);
  border: 1px solid var(--border-default);
  border-radius: var(--radius-sm);
  background: var(--bg-raised);
  color: var(--text-default);
  font: var(--text-caption);
  font-weight: 400;
  letter-spacing: 0;
  line-height: 1.6;
  text-align: left;
  white-space: normal;
  box-shadow: var(--shadow-md);
}
.kpi-hint:hover .kpi-hint-pop,
.kpi-hint:focus-visible .kpi-hint-pop {
  display: block;
}

.kpi-value-row {
  display: flex;
  align-items: baseline;
  min-height: 36px;
}

.kpi-value {
  font: var(--text-h3);
  font-weight: 700;
  color: var(--text-strong);
  font-variant-numeric: tabular-nums;
  overflow-wrap: anywhere;
}
.tone-brand .kpi-value {
  color: var(--brand-500);
}
.tone-success .kpi-value {
  color: var(--status-success);
}
.tone-warning .kpi-value {
  color: var(--status-warning);
}
.tone-danger .kpi-value {
  color: var(--status-danger);
}

.kpi-skeleton {
  display: inline-block;
  width: 72px;
  height: 26px;
  border-radius: var(--radius-sm);
  background: var(--bg-raised);
}

/* 数值变化：轻微淡入/上滑，保留 tabular-nums 与可读性 */
.kpi-value-enter-active {
  transition:
    opacity 220ms ease,
    transform 220ms var(--ease-out-expo);
}
.kpi-value-leave-active {
  transition:
    opacity 120ms ease,
    transform 120ms ease;
}
.kpi-value-enter-from {
  opacity: 0;
  transform: translateY(5px);
}
.kpi-value-leave-to {
  opacity: 0;
  transform: translateY(-3px);
}

.kpi-foot {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  flex-wrap: wrap;
  min-height: 18px;
  font: var(--text-caption);
}

.kpi-delta {
  font-weight: 600;
  font-variant-numeric: tabular-nums;
}
.kpi-delta.delta-up {
  color: var(--status-success);
}
.kpi-delta.delta-down {
  color: var(--status-danger);
}
.kpi-delta.delta-flat,
.kpi-delta.delta-none {
  color: var(--text-muted);
}

.kpi-previous,
.kpi-note {
  color: var(--text-subtle);
}

@media (prefers-reduced-motion: reduce) {
  .kpi-value-enter-active,
  .kpi-value-leave-active {
    transition: none;
  }
  .kpi-value-enter-from,
  .kpi-value-leave-to {
    transform: none;
  }
}
</style>
