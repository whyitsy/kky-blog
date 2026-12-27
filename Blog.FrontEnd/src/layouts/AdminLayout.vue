<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { RouterLink, RouterView, useRoute, useRouter } from 'vue-router'
import { useSiteStore } from '@/stores/site'
import { useAuthStore } from '@/stores/auth'
import { logout as logoutApi } from '@/api/auth'
import { DEFAULT_SITE_NAME } from '@/utils/site'
import { ADMIN_NAV_ITEMS, isAdminNavActive, resolveAdminTitle, type AdminNavItem } from '@/utils/adminNavigation'
import {
  ADMIN_NAV_PREFS_STORAGE_KEY,
  loadAdminNavPrefs,
  moveAdminNavItem,
  normalizeAdminNavPrefs,
  orderedAdminNavItems,
  reorderAdminNav,
  resetAdminNavPrefs,
  saveAdminNavPrefs,
  setHidden,
  visibleAdminNavItems,
  type AdminNavPrefs,
  type AdminNavStorage,
} from '@/utils/adminNavPreferences'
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

/** 浏览器存储访问收在函数里（模块顶层不碰 window，SSR 导入安全） */
function getNavStorage(): AdminNavStorage | null {
  if (typeof window === 'undefined') return null
  try {
    return window.localStorage
  } catch {
    /* 隐私模式等场景禁止访问 localStorage，按“无持久化”处理 */
    return null
  }
}

// ---------------- 侧栏顺序与显示/隐藏 ----------------
// 首次进入后台时同步读取（AdminLayout 只在浏览器端渲染；SSR 不渲染后台路由）。
// 无配置/坏配置由 loadAdminNavPrefs 兜底为默认顺序 + 全部显示。
const navPrefs = ref<AdminNavPrefs>(loadAdminNavPrefs(getNavStorage()))
const visibleNavItems = computed(() => visibleAdminNavItems(navPrefs.value))
const allNavItems = computed(() => orderedAdminNavItems(navPrefs.value))
const hiddenSet = computed(() => new Set(navPrefs.value.hidden))
const orderIndex = computed(() => new Map(allNavItems.value.map((item, index) => [item.to, index])))
const settingsOpen = ref(false)
const settingsPanel = ref<HTMLElement | null>(null)
const settingsTrigger = ref<HTMLButtonElement | null>(null)
const settingsNotice = ref('')

function applyNavPrefs(next: AdminNavPrefs) {
  const normalized = normalizeAdminNavPrefs(next)
  navPrefs.value = normalized
  // 每次修改都整体规范化后写回，避免并行/快速操作把某个导航项丢掉
  saveAdminNavPrefs(getNavStorage(), normalized)
}

// 高亮与标题继续基于完整 ADMIN_NAV_ITEMS（不受隐藏/重排影响）：
// 用「最长匹配」决定高亮与标题：/admin 是前缀项，否则访问 /admin/profile 会被 /admin 抢先命中
const currentItem = computed(() => {
  const matched = ADMIN_NAV_ITEMS.filter((item) => isAdminNavActive(item, route.path))
  return matched.sort((a, b) => b.to.length - a.to.length)[0] ?? null
})

const currentTitle = computed(() => resolveAdminTitle(route.path))

// ---------------- 拖拽排序 ----------------
type DropPosition = 'before' | 'after'

const draggingTo = ref<string | null>(null)
const dropTargetTo = ref<string | null>(null)
const dropPosition = ref<DropPosition>('before')
// 拖拽结束后浏览器仍可能补发一次 click；在短时间内拦掉，避免误触路由跳转
let suppressClick = false
let suppressTimer: ReturnType<typeof setTimeout> | null = null

function clearDragState() {
  draggingTo.value = null
  dropTargetTo.value = null
  dropPosition.value = 'before'
}

function scheduleClickSuppressReset() {
  if (suppressTimer !== null) clearTimeout(suppressTimer)
  suppressTimer = setTimeout(() => {
    suppressClick = false
    suppressTimer = null
  }, 150)
}

/** 计算插入到目标的 before/after：竖向列表看 Y，横向 tab（移动端侧栏）看 X */
function computeDropPosition(target: EventTarget | null, event: DragEvent): DropPosition {
  const el = target as HTMLElement | null
  const rect = el?.getBoundingClientRect()
  if (!rect) return 'before'

  const parent = el?.parentElement
  let horizontal = false
  if (parent) {
    const style = window.getComputedStyle(parent)
    horizontal = style.display.includes('flex') && style.flexDirection.startsWith('row')
  }
  if (horizontal) {
    return event.clientX < rect.left + rect.width / 2 ? 'before' : 'after'
  }
  return event.clientY < rect.top + rect.height / 2 ? 'before' : 'after'
}

function isDropTarget(item: AdminNavItem): boolean {
  return draggingTo.value !== null && dropTargetTo.value === item.to
}

function onItemDragStart(item: AdminNavItem, event: DragEvent) {
  suppressClick = false
  draggingTo.value = item.to
  dropTargetTo.value = null
  dropPosition.value = 'before'
  if (event.dataTransfer) {
    event.dataTransfer.effectAllowed = 'move'
    // Firefox 要求 dragstart 至少写入一次数据，拖拽才会真正开始
    event.dataTransfer.setData('text/plain', item.to)
  }
}

function onItemDragOver(item: AdminNavItem, event: DragEvent) {
  // 只接管由导航项发起的拖拽；外部文本/链接仍走浏览器默认行为
  if (!draggingTo.value) return
  event.preventDefault()
  if (event.dataTransfer) event.dataTransfer.dropEffect = 'move'
  if (draggingTo.value === item.to) {
    dropTargetTo.value = null
    return
  }
  dropTargetTo.value = item.to
  dropPosition.value = computeDropPosition(event.currentTarget, event)
}

function onItemDrop(item: AdminNavItem, event: DragEvent) {
  if (!draggingTo.value) return
  event.preventDefault()
  const fromTo = draggingTo.value
  const position = computeDropPosition(event.currentTarget, event)
  if (fromTo !== item.to) {
    applyNavPrefs(reorderAdminNav(navPrefs.value, fromTo, item.to, position))
  }
  suppressClick = true
  scheduleClickSuppressReset()
  clearDragState()
}

function onItemDragEnd() {
  if (draggingTo.value) {
    // 取消拖拽（Esc/拖到空白处）后也可能补发 click，同样短暂拦截
    suppressClick = true
    scheduleClickSuppressReset()
  }
  clearDragState()
}

/** 用捕获阶段拦截：确保先于 RouterLink 自身的点击导航处理执行 */
function onNavLinkClick(event: MouseEvent) {
  if (!suppressClick) return
  event.preventDefault()
  event.stopPropagation()
}

// ---------------- 导航设置面板 ----------------
async function openSettings() {
  settingsOpen.value = true
  settingsNotice.value = ''
  await nextTick()
  settingsPanel.value?.focus()
}

function closeSettings(options: { restoreFocus?: boolean } = {}) {
  if (!settingsOpen.value) return
  settingsOpen.value = false
  settingsNotice.value = ''
  if (options.restoreFocus) {
    void nextTick(() => settingsTrigger.value?.focus())
  }
}

function toggleSettings() {
  if (settingsOpen.value) closeSettings({ restoreFocus: true })
  else void openSettings()
}

function onToggleVisible(item: AdminNavItem, event: Event) {
  const input = event.target as HTMLInputElement | null
  if (!input) return
  applyNavPrefs(setHidden(navPrefs.value, item.to, !input.checked))
}

function onMove(item: AdminNavItem, delta: -1 | 1) {
  applyNavPrefs(moveAdminNavItem(navPrefs.value, item.to, delta))
}

function onResetNav() {
  applyNavPrefs(resetAdminNavPrefs())
  settingsNotice.value = '已恢复默认顺序并显示全部入口'
}

function onGlobalKeydown(event: KeyboardEvent) {
  if (event.key === 'Escape' && settingsOpen.value) {
    closeSettings({ restoreFocus: true })
  }
}

function onStorage(event: StorageEvent) {
  if (event.key !== null && event.key !== ADMIN_NAV_PREFS_STORAGE_KEY) return
  // 其它标签页修改了偏好：同步过来，避免并行操作后两边显示不一致
  navPrefs.value = loadAdminNavPrefs(getNavStorage())
}

// 路由切换时收起面板（从侧栏进入其它页面后不遮挡内容）
watch(
  () => route.fullPath,
  () => {
    if (settingsOpen.value) closeSettings()
  },
)

onMounted(() => {
  if (typeof window === 'undefined') return
  window.addEventListener('keydown', onGlobalKeydown)
  window.addEventListener('storage', onStorage)
})

onBeforeUnmount(() => {
  if (suppressTimer !== null) clearTimeout(suppressTimer)
  if (typeof window === 'undefined') return
  window.removeEventListener('keydown', onGlobalKeydown)
  window.removeEventListener('storage', onStorage)
})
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

      <nav class="admin-nav" aria-label="后台导航">
        <!-- 导航项支持拖拽排序（鼠标）；触屏/键盘请在「导航设置」里用上移/下移 -->
        <RouterLink
          v-for="item in visibleNavItems"
          :key="item.to"
          :to="item.to"
          class="console-nav-item"
          :class="{
            active: currentItem?.to === item.to,
            'nav-dragging': draggingTo === item.to,
            'drop-before': isDropTarget(item) && dropPosition === 'before',
            'drop-after': isDropTarget(item) && dropPosition === 'after',
          }"
          draggable="true"
          :title="`拖拽调整「${item.label}」的顺序`"
          @dragstart="onItemDragStart(item, $event)"
          @dragover="onItemDragOver(item, $event)"
          @drop="onItemDrop(item, $event)"
          @dragend="onItemDragEnd"
          @click.capture="onNavLinkClick"
        >
          <svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
            <path :d="item.icon" />
          </svg>
          <span>{{ item.label }}</span>
        </RouterLink>
        <p v-if="!visibleNavItems.length" class="hint nav-empty">
          侧栏入口已全部隐藏，可在下方「导航设置」中重新显示。
        </p>
      </nav>

      <div class="side-footer">
        <button
          ref="settingsTrigger"
          type="button"
          class="console-nav-item back-link nav-settings-trigger"
          :class="{ active: settingsOpen }"
          aria-haspopup="dialog"
          :aria-expanded="settingsOpen"
          aria-controls="admin-nav-settings-panel"
          aria-label="导航设置：自定义侧栏入口显示与顺序"
          @click="toggleSettings"
        >
          <svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
            <path d="M21 4h-7M10 4H3M21 12h-9M8 12H3M21 20h-5M12 20H3M14 2v4M8 10v4M16 18v4" />
          </svg>
          导航设置
        </button>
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

    <!-- 导航设置：Teleport 到 body，避免被侧栏的 sticky/overflow 裁切；
         桌面端贴近左下角“快捷入口”，手机端变为底部抽屉。 -->
    <Teleport v-if="settingsOpen" to="body">
      <div class="nav-settings-backdrop" @click.self="closeSettings({ restoreFocus: true })">
        <section
          id="admin-nav-settings-panel"
          ref="settingsPanel"
          class="panel nav-settings-panel"
          role="dialog"
          aria-modal="true"
          aria-labelledby="admin-nav-settings-title"
          tabindex="-1"
        >
          <header class="nav-settings-head">
            <div class="nav-settings-heading">
              <h2 id="admin-nav-settings-title" class="panel-title">导航设置</h2>
              <p class="hint">
                拖拽或上下移动调整顺序；隐藏只会从侧栏移除入口，页面仍可访问，顶部标题与高亮不受影响。
                设置仅保存在当前浏览器。
              </p>
            </div>
            <button
              type="button"
              class="btn btn-sm btn-icon btn-ghost"
              aria-label="关闭导航设置"
              title="关闭"
              @click="closeSettings({ restoreFocus: true })"
            >
              ×
            </button>
          </header>

          <ul class="nav-settings-list" aria-label="侧栏导航入口">
            <li
              v-for="item in allNavItems"
              :key="item.to"
              class="nav-setting-row"
              :class="{
                'is-hidden': hiddenSet.has(item.to),
                'nav-dragging': draggingTo === item.to,
                'drop-before': isDropTarget(item) && dropPosition === 'before',
                'drop-after': isDropTarget(item) && dropPosition === 'after',
              }"
              @dragover="onItemDragOver(item, $event)"
              @drop="onItemDrop(item, $event)"
            >
              <span
                class="nav-setting-handle"
                draggable="true"
                aria-hidden="true"
                title="按住拖拽调整顺序"
                @dragstart="onItemDragStart(item, $event)"
                @dragend="onItemDragEnd"
              >
                <svg viewBox="0 0 24 24" width="14" height="14" fill="currentColor" aria-hidden="true">
                  <circle cx="9" cy="6" r="1.6" />
                  <circle cx="15" cy="6" r="1.6" />
                  <circle cx="9" cy="12" r="1.6" />
                  <circle cx="15" cy="12" r="1.6" />
                  <circle cx="9" cy="18" r="1.6" />
                  <circle cx="15" cy="18" r="1.6" />
                </svg>
              </span>

              <span class="nav-setting-name">
                <svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                  <path :d="item.icon" />
                </svg>
                <span class="nav-setting-label">{{ item.label }}</span>
                <span v-if="hiddenSet.has(item.to)" class="badge">已隐藏</span>
              </span>

              <label
                class="switch nav-setting-switch"
                :title="hiddenSet.has(item.to) ? `在侧栏显示${item.label}` : `在侧栏隐藏${item.label}`"
              >
                <input
                  type="checkbox"
                  role="switch"
                  :checked="!hiddenSet.has(item.to)"
                  :aria-label="`在侧栏显示${item.label}`"
                  @change="onToggleVisible(item, $event)"
                />
              </label>

              <span class="nav-setting-order">
                <button
                  type="button"
                  class="btn btn-sm btn-icon btn-ghost"
                  :disabled="orderIndex.get(item.to) === 0"
                  :aria-label="`上移${item.label}`"
                  title="上移"
                  @click="onMove(item, -1)"
                >
                  ↑
                </button>
                <button
                  type="button"
                  class="btn btn-sm btn-icon btn-ghost"
                  :disabled="orderIndex.get(item.to) === allNavItems.length - 1"
                  :aria-label="`下移${item.label}`"
                  title="下移"
                  @click="onMove(item, 1)"
                >
                  ↓
                </button>
              </span>
            </li>
          </ul>

          <footer class="nav-settings-foot">
            <p class="hint nav-settings-note" aria-live="polite">
              {{ settingsNotice || '仅保存在当前浏览器，仅影响侧栏入口' }}
            </p>
            <div class="nav-settings-actions">
              <button type="button" class="btn btn-sm btn-ghost" @click="onResetNav">恢复默认</button>
              <button type="button" class="btn btn-sm btn-primary" @click="closeSettings({ restoreFocus: true })">
                完成
              </button>
            </div>
          </footer>
        </section>
      </div>
    </Teleport>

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
  /* 桌面固定侧栏；宽屏轻微加宽（216 → 240），不改变后台整体风格 */
  width: clamp(216px, 12vw, 240px);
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

/* 导航项整行可拖拽；用 grab 光标提示，拖拽中显示插入位置 */
.admin-nav .console-nav-item {
  cursor: grab;
}
.admin-nav .console-nav-item:active {
  cursor: grabbing;
}
.console-nav-item.nav-dragging {
  opacity: 0.45;
}
.console-nav-item.drop-before {
  background: color-mix(in srgb, var(--brand-500) 8%, transparent);
  box-shadow: inset 0 3px 0 0 var(--brand-500);
}
.console-nav-item.drop-after {
  background: color-mix(in srgb, var(--brand-500) 8%, transparent);
  box-shadow: inset 0 -3px 0 0 var(--brand-500);
}
.nav-empty {
  padding: var(--space-2) var(--space-3);
  line-height: 1.6;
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
  /* 后台横向留白随视口平滑变化：1024≈25px、1366≈33px、1920≈46px、2560≈61px、4K=72px。
     topbar 与 content 共用同一变量，保证两者水平对齐。 */
  --admin-gutter: clamp(16px, 2.4vw, 72px);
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
  width: 100%;
  padding: var(--space-6) var(--admin-gutter) var(--space-4);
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
  /* 不再限制 1200px：后台主内容始终吃满 .admin-main 的可用宽度，
     页面内再用栅格/双栏来组织空间（纯文字说明在页面内自行限制可读行宽）。 */
  padding: var(--space-6) var(--admin-gutter) var(--space-16);
  width: 100%;
  min-width: 0;
}

/* ---------- 导航设置面板 ---------- */
.nav-settings-backdrop {
  position: fixed;
  inset: 0;
  /* 模态设置面板需盖过右下角主题切换悬浮球（--z-toast），手机底部抽屉的“完成”才不会被挡住；
     仍低于全局路由进度条（--z-progress）。 */
  z-index: calc(var(--z-toast) + 1);
  display: flex;
  align-items: flex-end;
  justify-content: flex-start;
  padding: var(--space-4);
  background: var(--bg-overlay);
}

.nav-settings-panel {
  width: min(400px, 100%);
  max-height: min(78vh, 660px);
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  padding: var(--space-4);
  border-radius: var(--radius-lg);
  box-shadow: var(--shadow-lg);
  outline: none;
  overflow: hidden;
}

.nav-settings-head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: var(--space-3);
  flex-shrink: 0;
}
.nav-settings-heading {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
  min-width: 0;
}
.nav-settings-heading .hint {
  line-height: 1.6;
}
.nav-settings-head > .btn {
  flex-shrink: 0;
}

.nav-settings-list {
  display: flex;
  flex-direction: column;
  gap: 2px;
  flex: 1 1 auto;
  min-height: 0;
  overflow-y: auto;
  overscroll-behavior: contain;
}

.nav-setting-row {
  position: relative;
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto auto;
  align-items: center;
  gap: var(--space-2);
  padding: var(--space-2);
  border-radius: var(--radius-sm);
}
.nav-setting-row:hover {
  background: var(--bg-raised);
}
.nav-setting-row.nav-dragging {
  opacity: 0.45;
}
.nav-setting-row.drop-before {
  box-shadow: inset 0 3px 0 0 var(--brand-500);
}
.nav-setting-row.drop-after {
  box-shadow: inset 0 -3px 0 0 var(--brand-500);
}
.nav-setting-row.is-hidden .nav-setting-name {
  color: var(--text-subtle);
}

.nav-setting-handle {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 22px;
  height: 30px;
  flex-shrink: 0;
  color: var(--text-subtle);
  border-radius: var(--radius-xs);
  cursor: grab;
  user-select: none;
}
.nav-setting-handle:hover {
  color: var(--text-default);
  background: var(--bg-sunken);
}
.nav-setting-handle:active {
  cursor: grabbing;
}

.nav-setting-name {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 2px var(--space-2);
  min-width: 0;
  color: var(--text-default);
  font: var(--text-body-sm);
}
.nav-setting-name svg {
  flex-shrink: 0;
  color: var(--text-muted);
}
.nav-setting-label {
  min-width: 0;
  overflow-wrap: anywhere;
}
.nav-setting-name .badge {
  flex-shrink: 0;
}

.nav-setting-switch {
  flex-shrink: 0;
}

.nav-setting-order {
  display: inline-flex;
  align-items: center;
  gap: var(--space-1);
  flex-shrink: 0;
}
.nav-setting-order .btn {
  width: 32px;
  min-height: 32px;
  padding: 0;
}

.nav-settings-foot {
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  flex-shrink: 0;
  padding-top: var(--space-3);
  border-top: 1px solid var(--border-subtle);
}
.nav-settings-note {
  min-height: 1.2em;
  line-height: 1.5;
}
.nav-settings-actions {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: var(--space-2);
  flex-wrap: wrap;
}

/* ---------- 窄屏：侧边栏折叠为横向滚动 tab ---------- */
@media (max-width: 880px) {
  .admin-shell {
    flex-direction: column;
  }
  .admin-main {
    --admin-gutter: var(--space-4);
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
  /* 横向 tab 的插入指示线改为左右方向，和实际落位一致 */
  .admin-nav .console-nav-item.drop-before {
    box-shadow: inset 3px 0 0 0 var(--brand-500);
  }
  .admin-nav .console-nav-item.drop-after {
    box-shadow: inset -3px 0 0 0 var(--brand-500);
  }
  /* 快捷入口（含导航设置）在窄屏拼成横向一组，跟随侧栏横向滚动 */
  .side-footer {
    flex-direction: row;
    align-items: center;
    gap: var(--space-1);
    padding-top: 0;
    padding-left: var(--space-2);
    border-top: 0;
    border-left: 1px solid var(--border-subtle);
    flex-shrink: 0;
  }
  .side-footer-label {
    display: none;
  }
  .side-footer .back-link {
    width: auto;
  }
  .admin-topbar {
    padding: var(--space-5) var(--admin-gutter) var(--space-3);
  }
  .who {
    display: none;
  }
  .admin-content {
    padding: var(--space-4) var(--admin-gutter) var(--space-16);
  }
}

/* 手机：导航设置面板改为底部抽屉，宽度跟随视口，不横向溢出 */
@media (max-width: 640px) {
  .nav-settings-backdrop {
    padding: 0;
  }
  .nav-settings-panel {
    width: 100%;
    max-height: 84vh;
    max-height: 84dvh;
    border-radius: var(--radius-lg) var(--radius-lg) 0 0;
  }
  .nav-setting-order .btn {
    width: 34px;
    min-height: 34px;
  }
}
</style>
