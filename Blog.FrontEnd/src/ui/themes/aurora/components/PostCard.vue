<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'
import type { PostListItemDto } from '@/types'
import { categoryPath, postPath } from '@/utils/seo'

/** 文章卡片：封面 + 分类徽章 + 标题/摘要 + 日期/浏览 + 标签。
 *
 * 首页和文章列表页共用同一套尺寸（3 列栅格）：封面 16:9、标题 18px（最多两行）、
 * 摘要 15px，卡片宽度由所在容器决定 —— 首页容器更宽，单卡也就比列表页略大一点。
 */
const props = defineProps<{ post: PostListItemDto }>()

const publishDate = computed(() => {
  if (!props.post.publishedAt) return '未发布'
  return new Date(props.post.publishedAt).toLocaleDateString('zh-CN', {
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  })
})
</script>

<template>
  <RouterLink
    :to="postPath(post.slug)"
    class="post-card card"
    :data-post-id="post.id"
    :data-post-slug="post.slug"
  >
    <div class="cover">
      <img v-if="post.coverImage" :src="post.coverImage" :alt="post.title" loading="lazy" />
      <div v-else class="cover-placeholder cover-fallback" />
      <!-- 分类：跳到该分类的规范页（用全局 .category-badge 与标签徽章区分）；无 slug 时仅展示 -->
      <RouterLink
        v-if="post.categoryId && post.categorySlug"
        :to="categoryPath(post.categorySlug)"
        class="cover-category category-badge"
        @click.stop
      >
        {{ post.categoryName }}
      </RouterLink>
      <span v-else-if="post.categoryName" class="cover-category category-badge">
        {{ post.categoryName }}
      </span>
    </div>

    <div class="card-body">
      <h3 class="card-title">{{ post.title }}</h3>
      <p class="card-summary">{{ post.summary }}</p>

      <div class="card-meta">
        <time class="meta-date">{{ publishDate }}</time>
        <span class="meta-views">
          <svg viewBox="0 0 24 24" width="13" height="13" fill="none" stroke="currentColor" stroke-width="2">
            <path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7-10-7-10-7Z" />
            <circle cx="12" cy="12" r="3" />
          </svg>
          {{ post.viewCount }}
        </span>
      </div>

      <div v-if="post.tags.length" class="card-tags">
        <span v-for="tag in post.tags" :key="tag.id" class="tag-badge">{{ tag.name }}</span>
      </div>
    </div>
  </RouterLink>
</template>

<style scoped>
.post-card {
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.post-card:hover {
  transform: translateY(-4px);
  border-color: var(--border-default);
  box-shadow: var(--shadow-md), var(--glow-purple);
}

.cover {
  position: relative;
  aspect-ratio: 16 / 9;
  overflow: hidden;
  background: var(--bg-sunken);
}

.cover img {
  width: 100%;
  height: 100%;
  object-fit: cover;
  transition: transform var(--transition-normal);
}

.post-card:hover .cover img {
  transform: scale(1.04);
}

/* 默认封面：视觉由 theme.css 的 .cover-fallback 提供（低饱和极光暗纹），
   这里只负责把占位块撑满封面区域 */
.cover-placeholder {
  width: 100%;
  height: 100%;
}

/* 只负责「钉在封面左上角」的定位；
   视觉（渐变底色/圆角/字号）全部交给全局 .category-badge。
   注意：不要在这里再写 background/color，否则会覆盖全局样式
   （scoped 选择器带 data-v 属性，优先级高于全局类）。 */
.cover-category {
  position: absolute;
  top: var(--space-3);
  left: var(--space-3);
  z-index: 2;
}

/* 封面 → 正文的衔接（参考 workspace/Blog 的 ArticleCard）：
   · 正文整体上移 64px，压住封面底部，文字区与图片不再各占一半硬拼；
   · 正文自身铺一层「透明 → 卡片底色」的竖向渐变：封面在底部 64px 内自然淡出，
     文字落在渐变末端的实底上（图片从文字后面淡出，而不是在图上盖一块遮罩）；
   · 不再做内缩/圆角/落影的独立面板，卡片始终是一张连续的面板。
   渐变终点必须精确等于卡片底色（--bg-surface），否则会看出两层颜色。 */
.card-body {
  position: relative;
  z-index: 1;
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  margin: -64px 0 0;
  padding: 72px var(--space-5) var(--space-5);
  background: linear-gradient(
    180deg,
    transparent 0,
    color-mix(in srgb, var(--bg-surface) 35%, transparent) 22px,
    color-mix(in srgb, var(--bg-surface) 75%, transparent) 46px,
    var(--bg-surface) 64px
  );
  flex: 1;
}

.card-title {
  font-size: 18px;
  font-weight: 600;
  line-height: 1.42;
  color: var(--text-strong);
  display: -webkit-box;
  -webkit-line-clamp: 2;
  -webkit-box-orient: vertical;
  overflow: hidden;
  transition: color var(--transition-fast);
}

.post-card:hover .card-title {
  color: var(--brand-500);
}

.card-summary {
  font: var(--text-body-sm);
  color: var(--text-muted);
  display: -webkit-box;
  -webkit-line-clamp: 2;
  -webkit-box-orient: vertical;
  overflow: hidden;
  flex: 1;
}

.card-meta {
  display: flex;
  align-items: center;
  justify-content: space-between;
  font: var(--text-caption);
  color: var(--text-subtle);
}

.meta-views {
  display: inline-flex;
  align-items: center;
  gap: 4px;
}

.card-tags {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
}
</style>
