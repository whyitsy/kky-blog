<script setup lang="ts">
/** 页签数据说明条：时区 / 数据起始日 / 最近更新时间 / 额外说明（如对比区间） */
withDefaults(
  defineProps<{
    timezone?: string
    dataSince?: string | null
    showDataSince?: boolean
    updatedAt?: Date | null
    extra?: string
  }>(),
  {
    timezone: '',
    dataSince: null,
    showDataSince: true,
    updatedAt: null,
    extra: '',
  },
)
</script>

<template>
  <div class="meta-line" role="note">
    <span v-if="timezone" class="meta-item">时区 {{ timezone }}</span>
    <span v-if="showDataSince" class="meta-item">
      数据起始日 {{ dataSince || '暂无埋点数据' }}
    </span>
    <span v-if="updatedAt" class="meta-item">最近更新 {{ updatedAt.toLocaleTimeString('zh-CN', { hour12: false }) }}</span>
    <span v-if="extra" class="meta-item meta-extra">{{ extra }}</span>
  </div>
</template>

<style scoped>
.meta-line {
  display: flex;
  align-items: center;
  gap: var(--space-2) var(--space-4);
  flex-wrap: wrap;
  font: var(--text-caption);
  color: var(--text-subtle);
}
.meta-extra {
  color: var(--text-muted);
}
</style>
