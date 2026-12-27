<script setup lang="ts">
/**
 * 看板全局时间控制条：7/30/90/365 天预设 + 自定义日期（≤365 天）+ 对比上一周期 + 刷新。
 * 日期以 URL query 为准（由外壳读写），本组件只发事件 + 做基础校验；
 * 最终合法性以后端 4001 校验为准（错误会显示在页签错误条里）。
 */
import { computed, ref, watch } from 'vue'
import {
  RANGE_PRESETS,
  validateRange,
  type RangePreset,
} from '@/utils/analyticsFormat'

const props = withDefaults(
  defineProps<{
    from: string
    to: string
    preset: RangePreset
    compare?: boolean
    showCompare?: boolean
    loading?: boolean
    timezone?: string
    dataSince?: string | null
    updatedAt?: Date | null
    rangeError?: string
  }>(),
  {
    compare: true,
    showCompare: false,
    loading: false,
    timezone: '',
    dataSince: null,
    updatedAt: null,
    rangeError: '',
  },
)

const emit = defineEmits<{
  (e: 'preset', preset: Exclude<RangePreset, 'custom'>): void
  (e: 'custom', range: { from: string; to: string }): void
  (e: 'update:compare', value: boolean): void
  (e: 'refresh'): void
}>()

const inputError = ref('')

const autoError = computed(() => validateRange(props.from, props.to))
const displayedError = computed(() => inputError.value || props.rangeError || autoError.value)

watch(
  () => [props.from, props.to],
  () => {
    // 外部（URL/预设）把区间改回合法后，清掉旧的输入错误
    if (!validateRange(props.from, props.to)) inputError.value = ''
  },
)

function onFromChange(event: Event): void {
  const value = (event.target as HTMLInputElement).value
  const error = validateRange(value, props.to)
  inputError.value = error
  if (!error) emit('custom', { from: value, to: props.to })
}

function onToChange(event: Event): void {
  const value = (event.target as HTMLInputElement).value
  const error = validateRange(props.from, value)
  inputError.value = error
  if (!error) emit('custom', { from: props.from, to: value })
}

function onCompareChange(event: Event): void {
  emit('update:compare', (event.target as HTMLInputElement).checked)
}

const updatedText = computed(() => {
  if (!props.updatedAt) return ''
  const d = props.updatedAt
  const pad = (n: number) => (n < 10 ? `0${n}` : String(n))
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`
})
</script>

<template>
  <div class="analytics-bar card">
    <div class="analytics-bar-row">
      <div class="preset-group" role="group" aria-label="时间范围预设">
        <button
          v-for="p in RANGE_PRESETS"
          :key="p.value"
          type="button"
          class="preset-btn"
          :class="{ active: preset === p.value }"
          :aria-pressed="preset === p.value"
          @click="emit('preset', p.value)"
        >
          {{ p.label }}
        </button>
        <span v-if="preset === 'custom'" class="preset-custom-badge">自定义</span>
      </div>

      <div class="date-fields">
        <label class="date-field">
          <span class="date-label">开始</span>
          <input
            class="date-input"
            type="date"
            :value="from"
            :max="to"
            aria-label="开始日期"
            @change="onFromChange"
          />
        </label>
        <span class="date-sep" aria-hidden="true">至</span>
        <label class="date-field">
          <span class="date-label">结束</span>
          <input
            class="date-input"
            type="date"
            :value="to"
            :min="from"
            aria-label="结束日期"
            @change="onToChange"
          />
        </label>
      </div>

      <div class="bar-actions">
        <label v-if="showCompare" class="compare-toggle">
          <input type="checkbox" :checked="compare" @change="onCompareChange" />
          <span>对比上一周期</span>
        </label>
        <button
          type="button"
          class="btn btn-ghost btn-sm"
          :disabled="loading"
          :aria-busy="loading"
          @click="emit('refresh')"
        >
          {{ loading ? '刷新中…' : '刷新' }}
        </button>
      </div>
    </div>

    <p v-if="displayedError" class="bar-error" role="alert">{{ displayedError }}</p>

    <div v-if="timezone || dataSince || updatedText" class="bar-meta">
      <span v-if="timezone">时区 {{ timezone }}</span>
      <span v-if="dataSince">数据起始日 {{ dataSince }}</span>
      <span v-else>暂无埋点数据</span>
      <span v-if="updatedText">最近更新 {{ updatedText }}</span>
    </div>
  </div>
</template>

<style scoped>
.analytics-bar {
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  padding: var(--space-3) var(--space-4);
  transition: none;
}

.analytics-bar-row {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  flex-wrap: wrap;
}

.preset-group {
  display: inline-flex;
  align-items: center;
  gap: 2px;
  padding: 2px;
  border: 1px solid var(--border-default);
  border-radius: 999px;
  background: var(--bg-raised);
  flex-wrap: wrap;
}

.preset-btn {
  padding: 4px 12px;
  border: none;
  border-radius: 999px;
  background: transparent;
  font: var(--text-caption);
  color: var(--text-muted);
  cursor: pointer;
  white-space: nowrap;
  transition:
    color var(--transition-fast),
    background var(--transition-fast);
}
.preset-btn:hover {
  color: var(--text-strong);
}
.preset-btn.active {
  background: color-mix(in srgb, var(--brand-500) 16%, transparent);
  color: var(--brand-500);
  font-weight: 600;
}

.preset-custom-badge {
  padding: 2px 8px;
  font: var(--text-caption);
  color: var(--brand-500);
  white-space: nowrap;
}

.date-fields {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  flex-wrap: wrap;
}

.date-field {
  display: inline-flex;
  align-items: center;
  gap: var(--space-1);
}

.date-label {
  font: var(--text-caption);
  color: var(--text-subtle);
  white-space: nowrap;
}

.date-input {
  padding: 4px 8px;
  border: 1px solid var(--border-default);
  border-radius: var(--radius-sm);
  background: var(--bg-raised);
  color: var(--text-default);
  font: var(--text-caption);
  color-scheme: inherit;
}

.date-sep {
  font: var(--text-caption);
  color: var(--text-subtle);
}

.bar-actions {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  flex-wrap: wrap;
  margin-left: auto;
}

.compare-toggle {
  display: inline-flex;
  align-items: center;
  gap: var(--space-2);
  font: var(--text-caption);
  color: var(--text-muted);
  cursor: pointer;
  white-space: nowrap;
}
.compare-toggle input {
  accent-color: var(--brand-500);
}

.bar-error {
  margin: 0;
  font: var(--text-caption);
  color: var(--status-danger);
}

.bar-meta {
  display: flex;
  align-items: center;
  gap: var(--space-4);
  flex-wrap: wrap;
  font: var(--text-caption);
  color: var(--text-subtle);
}

@media (max-width: 640px) {
  .bar-actions {
    margin-left: 0;
  }
  .date-input {
    max-width: 120px;
  }
}
</style>
