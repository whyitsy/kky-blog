<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink, RouterView, useRoute, useRouter } from 'vue-router'
import { useSiteStore } from '@/stores/site'
import { useAuthStore } from '@/stores/auth'
import { logout as logoutApi } from '@/api/auth'
import { DEFAULT_SITE_NAME } from '@/utils/site'
import { ADMIN_NAV_ITEMS, isAdminNavActive, resolveAdminTitle } from '@/utils/adminNavigation'
import { SiteLogo, ThemeSwitcher } from '@/ui'

const route = useRoute()
const router = useRouter()
const site = useSiteStore()
const auth = useAuthStore()

async function onLogout() {
  try {
    // 后端提升 TokenVersion，使该账号所有旧 token 立即失效
    await logoutApi()
  } catch {
    /* 请求失败也要清理本地，避免登不出去 */
  }
  auth.clear()
  await router.replace({ name: 'login' })
}

const navItems = ADMIN_NAV_ITEMS

// 用「最长匹配」决定高亮与标题：/admin 是前缀项，否则访问 /admin/profile 会被 /admin 抢先命中
const currentItem = computed(() => {
  const matched = navItems.filter((item) => isAdminNavActive(item, route.path))
  return matched.sort((a, b) => b.to.length - a.to.length)[0] ?? null
})

const currentTitle = computed(() => resolveAdminTitle(route.path))
</script>

<template>
  <div class="admin-shell">
    <aside class="admin-side">
      <!-- 品牌区可点击回首页：与 AuthorLayout 的 .brand / 前台导航条保持一致。
           后台是全屏独立布局，没有前台导航条，这里是回到站点的唯一入口。 -->
      <RouterLink to="/" class="admin-brand">
        <SiteLogo :size="34" />
        <span class="brand-text">
          <strong>{{ site.config?.siteName || DEFAULT_SITE_NAME }}</strong>
          <em>管理后台</em>
        </span>
      </RouterLink>

      <nav class="admin-nav">
        <RouterLink
          v-for="item in navItems"
          :key="item.to"
          :to="item.to"
          class="console-nav-item"
          :class="{ active: currentItem?.to === item.to }"
        >
          <svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
            <path :d="item.icon" />
          </svg>
          <span>{{ item.label }}</span>
        </RouterLink>
      </nav>

      <div class="side-footer">
        <span class="label side-footer-label">快捷入口</span>
        <button class="console-nav-item back-link" @click="router.push('/me')">
          <svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
            <path d="M12 20h9M16.5 3.5a2.12 2.12 0 0 1 3 3L7 19l-4 1 1-4Z" />
          </svg>
          我的写作台
        </button>
        <button class="console-nav-item back-link" @click="router.push('/')">
          <svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
            <path d="M19 12H5m0 0 6-6m-6 6 6 6" />
          </svg>
          返回前台
        </button>
      </div>
    </aside>

    <div class="admin-main">
      <header class="admin-topbar">
        <h1 class="admin-title">{{ currentTitle }}</h1>
        <div class="topbar-right">
          <span class="who">
            <span class="who-email">{{ auth.user?.email }}</span>
            <span class="hint">{{ auth.role }}</span>
          </span>
          <button class="btn btn-ghost btn-sm" @click="onLogout">退出登录</button>
        </div>
      </header>

      <div class="admin-content">
        <RouterView v-slot="{ Component }">
          <Transition name="page" mode="out-in">
            <component :is="Component" />
          </Transition>
        </RouterView>
      </div>
    </div>

    <ThemeSwitcher />
  </div>
</template>

<style scoped>
.admin-shell {
  flex: 1;
  display: flex;
  align-items: stretch;
  min-height: 100vh;
}

/* ---------- 侧边栏 ---------- */
.admin-side {
  width: 216px;
  background: var(--bg-surface);
  border-right: 1px solid var(--border-subtle);
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: var(--space-6);
  padding: var(--space-6) var(--space-3);
  /* 侧栏固定，不随右侧内容滚动。
     改之前这里没有任何高度约束，外层 .admin-shell 是 align-items: stretch，
     于是侧栏跟着内容一起变高、整个滚走 —— 长列表页上按钮就"消失"了。
     用 sticky + 100vh：内容比视口高时侧栏保持贴顶，自身超高时独立滚动。 */
  position: sticky;
  top: 0;
  height: 100vh;
  overflow-y: auto;
}

.admin-brand {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  padding: 0 var(--space-3);
  /* 它是 <RouterLink>：去掉链接下划线，并给一个可点击的反馈 */
  border-radius: var(--radius-sm);
  transition: opacity var(--transition-fast);
}
.admin-brand:hover {
  opacity: 0.8;
}

.brand-text {
  display: flex;
  flex-direction: column;
  min-width: 0;
}
.brand-text strong {
  font: var(--text-body-sm);
  font-weight: 700;
  color: var(--text-strong);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.brand-text em {
  font: var(--text-caption);
  font-style: normal;
  color: var(--text-subtle);
}

.admin-nav {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
  flex: 1;
}

.side-footer {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
  padding-top: var(--space-3);
  border-top: 1px solid var(--border-subtle);
}

.side-footer-label {
  padding: 0 var(--space-3) var(--space-1);
}

/* 快捷入口与导航项同规格，但它是 <button>：铺满宽度、文字左对齐 */
.back-link {
  width: 100%;
  text-align: left;
}
.back-link svg {
  flex-shrink: 0;
}

/* ---------- 主内容区 ---------- */
.admin-main {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
}

.admin-topbar {
  display: flex;
  border-bottom: 1px solid var(--border-subtle);
  align-items: baseline;
  justify-content: space-between;
  gap: var(--space-4);
  flex-wrap: wrap;
  padding: var(--space-6) var(--space-8) var(--space-4);
}

.admin-title {
  font: var(--text-h2);
}

.topbar-right {
  display: flex;
  align-items: center;
  gap: var(--space-3);
}
.who {
  display: flex;
  flex-direction: column;
  align-items: flex-end;
  line-height: 1.3;
}
.who-email {
  font: var(--text-body-sm);
  font-weight: 600;
  color: var(--text-strong);
}

.admin-content {
  padding: var(--space-6) var(--space-8) var(--space-16);
  width: 100%;
  max-width: var(--size-container);
}

/* ---------- 窄屏：侧边栏折叠为横向滚动 tab ---------- */
@media (max-width: 880px) {
  .admin-shell {
    flex-direction: column;
  }
  .admin-side {
    /* 桌面态的 position:sticky + height:100vh 是为「侧栏独立滚动」服务的。
       折叠成横向 tab 之后这个高度约束就成了 bug：横向 tab 会撑满整个视口高度，
       而它本该只占一行。媒体查询只覆盖写在其中属性，**不会自动撤销其它规则**，
       所以必须在这里显式复位。 */
    position: static;
    height: auto;
    width: 100%;
    flex-direction: row;
    align-items: center;
    gap: var(--space-3);
    padding: var(--space-3) var(--space-4);
    border-right: 0;
    border-bottom: 1px solid var(--border-subtle);
    overflow-x: auto;
  }
  .admin-brand {
    padding: 0;
    flex-shrink: 0;
  }
  .brand-text em {
    display: none;
  }
  .admin-nav {
    flex-direction: row;
    flex-wrap: nowrap;
    gap: var(--space-1);
    flex: 0 0 auto;
  }
  .admin-nav .console-nav-item,
  .back-link {
    padding: var(--space-2) var(--space-3);
    white-space: nowrap;
    flex-shrink: 0;
  }
  .admin-topbar {
    padding: var(--space-5) var(--space-4) var(--space-3);
  }
  .who {
    display: none;
  }
  .admin-content {
    padding: var(--space-4) var(--space-4) var(--space-16);
  }
}
</style>
