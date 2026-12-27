<script setup lang="ts">
/**
 * 轻量数据表格（看板通用）：
 * - 列由配置声明，单元格可通过 `cell-<key>` 作用域插槽自定义（链接、徽章等）；
 * - 横向可滚动（360px 可用），支持 maxHeight 纵向滚动、caption、空态；
 * - 默认格式化：null/undefined/'' → —，布尔 → 是/否，数字 → 千分位；
 *   明细/导出场景由调用方自己格式化（不在这里猜业务语义）。
 */
import { formatNumber } from '@/utils/analyticsFormat'

interface DataColumn {
  key: string
  label: string
  align?: 'left' | 'right' | 'center'
  width?: string
  mono?: boolean
}

const props = withDefaults(
  defineProps<{
    columns: DataColumn[]
    rows: Record<string, unknown>[]
    caption?: string
    emptyText?: string
    maxHeight?: string
    dense?: boolean
    rowKey?: string
  }>(),
  { caption: '', emptyText: '暂无数据', maxHeight: '', dense: false, rowKey: '' },
)

function display(value: unknown): string {
  if (value === null || value === undefined || value === '') return '—'
  if (typeof value === 'boolean') return value ? '是' : '否'
  if (typeof value === 'number') return Number.isFinite(value) ? formatNumber(value) : '—'
  return String(value)
}

function keyOf(row: Record<string, unknown>, index: number): string {
  if (props.rowKey) {
    const value = row[props.rowKey]
    if (value !== null && value !== undefined && value !== '') return String(value)
  }
  return String(index)
}
</script>

<template>
  <div
    class="data-table-wrap"
    :style="maxHeight ? { maxHeight, overflowY: 'auto' } : undefined"
  >
    <table class="data-table" :class="{ dense }">
      <caption v-if="caption">
        {{ caption }}
      </caption>
      <thead>
        <tr>
          <th
            v-for="col in columns"
            :key="col.key"
            scope="col"
            :style="col.width ? { width: col.width } : undefined"
            :class="[`align-${col.align ?? 'left'}`]"
          >
            {{ col.label }}
          </th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="(row, index) in rows" :key="keyOf(row, index)">
          <td
            v-for="col in columns"
            :key="col.key"
            :class="[`align-${col.align ?? 'left'}`, { mono: col.mono }]"
          >
            <slot :name="`cell-${col.key}`" :row="row" :value="row[col.key]">
              {{ display(row[col.key]) }}
            </slot>
          </td>
        </tr>
        <tr v-if="rows.length === 0" class="data-table-empty-row">
          <td :colspan="columns.length">{{ emptyText }}</td>
        </tr>
      </tbody>
    </table>
  </div>
</template>

<style scoped>
.data-table-wrap {
  width: 100%;
  overflow-x: auto;
  border: 1px solid var(--border-subtle);
  border-radius: var(--radius-md);
  background: color-mix(in srgb, var(--bg-surface) 80%, transparent);
}

.data-table {
  width: 100%;
  border-collapse: collapse;
  font: var(--text-caption);
  color: var(--text-default);
}

.data-table caption {
  padding: var(--space-2) var(--space-3);
  text-align: left;
  font: var(--text-caption);
  color: var(--text-subtle);
}

.data-table th,
.data-table td {
  padding: var(--space-2) var(--space-3);
  border-bottom: 1px solid var(--border-subtle);
  vertical-align: top;
  text-align: left;
  white-space: nowrap;
}

.data-table.dense th,
.data-table.dense td {
  padding: 6px var(--space-2);
}

.data-table th {
  position: sticky;
  top: 0;
  z-index: 1;
  background: var(--bg-raised);
  color: var(--text-muted);
  font-weight: 600;
  letter-spacing: 0.5px;
}

.data-table tbody tr:last-child td {
  border-bottom: none;
}

.data-table tbody tr:hover td {
  background: color-mix(in srgb, var(--brand-500) 5%, transparent);
}

.data-table td {
  /* 窄屏（360px）不把列挤成竖排：表格保持可读宽度并在外层横向滚动 */
  white-space: nowrap;
  overflow-wrap: normal;
  min-width: 64px;
}

.align-right {
  text-align: right !important;
  font-variant-numeric: tabular-nums;
}
.align-center {
  text-align: center !important;
}
.mono {
  font-family: var(--font-mono);
  font-size: 12px;
}

.data-table-empty-row td {
  padding: var(--space-6) var(--space-3);
  text-align: center;
  color: var(--text-subtle);
  white-space: normal;
}
</style>
