<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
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
  saveAdminNavPrefs,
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

// ---------------- 侧栏顺序（拖拽手柄 / 键盘方向键） ----------------
// 首次进入后台时同步读取（AdminLayout 只在浏览器端渲染；SSR 不渲染后台路由）。
// 无配置/坏配置由 loadAdminNavPrefs 兜底为默认顺序；旧的 v1 hidden 会被忽略（不再隐藏任何入口）。
const navPrefs = ref<AdminNavPrefs>(loadAdminNavPrefs(getNavStorage()))
const navItems = computed(() => orderedAdminNavItems(navPrefs.value))

function applyNavPrefs(next: AdminNavPrefs) {
  const normalized = normalizeAdminNavPrefs(next)
  navPrefs.value = normalized
  // 每次修改都整体规范化后写回，避免快速操作把某个导航项丢掉
  saveAdminNavPrefs(getNavStorage(), normalized)
}

// 高亮与标题始终基于完整 ADMIN_NAV_ITEMS：
// 用「最长匹配」决定高亮与标题：/admin 是前缀项，否则访问 /admin/profile 会被 /admin 抢先命中
const currentItem = computed(() => {
  const matched = ADMIN_NAV_ITEMS.filter((item) => isAdminNavActive(item, route.path))
  return matched.sort((a, b) => b.to.length - a.to.length)[0] ?? null
})

const currentTitle = computed(() => resolveAdminTitle(route.path))

// ---------------- 拖拽排序（仅拖拽手柄可发起；支持鼠标与触摸指针） ----------------
type DropPosition = 'before' | 'after'

interface PointerDragState {
  fromTo: string
  pointerId: number
  startX: number
  startY: number
  moved: boolean
}

const draggingTo = ref<string | null>(null)
const dropTargetTo = ref<string | null>(null)
const dropPosition = ref<DropPosition>('before')
let pointerDrag: PointerDragState | null = null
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

/** 依据指针在目标项内的位置判断落在前面还是后面；竖向侧栏看 Y，手机横向 tab 看 X */
function dropPositionFromTarget(target: HTMLElement, clientX: number, clientY: number): DropPosition {
  const parent = target.parentElement
  let horizontal = false
  if (parent) {
    const style = window.getComputedStyle(parent)
    horizontal = style.display.includes('flex') && style.flexDirection.startsWith('row')
  }
  const rect = target.getBoundingClientRect()
  if (horizontal) return clientX < rect.left + rect.width / 2 ? 'before' : 'after'
  return clientY < rect.top + rect.height / 2 ? 'before' : 'after'
}

function isDropTarget(item: AdminNavItem): boolean {
  return draggingTo.value !== null && dropTargetTo.value === item.to
}

function dragTargetAt(clientX: number, clientY: number): { to: string; position: DropPosition } | null {
  if (!pointerDrag) return null
  const element = document.elementFromPoint(clientX, clientY) as HTMLElement | null
  const target = element?.closest('.admin-nav .nav-item') as HTMLElement | null
  const to = target?.dataset.navTo
  if (!target || !to || to === pointerDrag.fromTo) return null
  return { to, position: dropPositionFromTarget(target, clientX, clientY) }
}

function removeDragListeners() {
  window.removeEventListener('pointermove', onDragPointerMove)
  window.removeEventListener('pointerup', onDragPointerUp)
  window.removeEventListener('pointercancel', onDragPointerCancel)
}

function onHandlePointerDown(item: AdminNavItem, event: PointerEvent) {
  if (pointerDrag) return
  if (event.pointerType === 'mouse' && event.button !== 0) return

  suppressClick = false
  pointerDrag = {
    fromTo: item.to,
    pointerId: event.pointerId,
    startX: event.clientX,
    startY: event.clientY,
    moved: false,
  }
  draggingTo.value = item.to
  dropTargetTo.value = null
  dropPosition.value = 'before'
  // 避免按下手柄时选中文本/触发页面滚动（手柄本身还有 touch-action: none）
  event.preventDefault()
  const handle = event.currentTarget as HTMLElement | null
  handle?.focus?.()
  try {
    handle?.setPointerCapture?.(event.pointerId)
  } catch {
    /* 某些环境不支持 pointer capture；window 监听仍能完成拖拽 */
  }
  window.addEventListener('pointermove', onDragPointerMove, { passive: false })
  window.addEventListener('pointerup', onDragPointerUp)
  window.addEventListener('pointercancel', onDragPointerCancel)
}

function onDragPointerMove(event: PointerEvent) {
  if (!pointerDrag || event.pointerId !== pointerDrag.pointerId) return
  if (!pointerDrag.moved) {
    const dx = event.clientX - pointerDrag.startX
    const dy = event.clientY - pointerDrag.startY
    if (Math.hypot(dx, dy) < 4) return
    pointerDrag.moved = true
  }
  event.preventDefault()
  const target = dragTargetAt(event.clientX, event.clientY)
  if (!target) {
    dropTargetTo.value = null
    return
  }
  dropTargetTo.value = target.to
  dropPosition.value = target.position
}

function finishPointerDrag(cancel: boolean) {
  if (!pointerDrag) return
  const { fromTo, moved } = pointerDrag
  const targetTo = dropTargetTo.value
  const position = dropPosition.value
  pointerDrag = null
  removeDragListeners()
  if (!cancel && moved && targetTo && targetTo !== fromTo) {
    applyNavPrefs(reorderAdminNav(navPrefs.value, fromTo, targetTo, position))
  }
  if (moved) {
    suppressClick = true
    scheduleClickSuppressReset()
  }
  clearDragState()
}

function onDragPointerUp(event: PointerEvent) {
  if (!pointerDrag || event.pointerId !== pointerDrag.pointerId) return
  event.preventDefault()
  finishPointerDrag(false)
}

function onDragPointerCancel(event: PointerEvent) {
  if (!pointerDrag || event.pointerId !== pointerDrag.pointerId) return
  finishPointerDrag(true)
}

/** 键盘无障碍：手柄聚焦后按 ↑/↓ 上下移动一项（触屏用户则拖拽手柄） */
function onHandleKeydown(item: AdminNavItem, event: KeyboardEvent) {
  if (event.key !== 'ArrowUp' && event.key !== 'ArrowDown') return
  event.preventDefault()
  applyNavPrefs(moveAdminNavItem(navPrefs.value, item.to, event.key === 'ArrowUp' ? -1 : 1))
}

/** 用捕获阶段拦截拖拽结束后可能补发的 click，确保不会误触路由跳转 */
function onNavLinkClick(event: MouseEvent) {
  if (!suppressClick) return
  event.preventDefault()
  event.stopPropagation()
}

function onHandleClick(event: MouseEvent) {
  // 手柄只用于拖拽/方向键排序；点击不导航
  event.preventDefault()
  event.stopPropagation()
}

function onStorage(event: StorageEvent) {
  if (event.key !== null && event.key !== ADMIN_NAV_PREFS_STORAGE_KEY) return
  // 其它标签页修改了顺序：同步过来，避免并行操作后两边显示不一致
  navPrefs.value = loadAdminNavPrefs(getNavStorage())
}

onMounted(() => {
  if (typeof window === 'undefined') return
  window.addEventListener('storage', onStorage)
})

onBeforeUnmount(() => {
  if (suppressTimer !== null) clearTimeout(suppressTimer)
  removeDragListeners()
  pointerDrag = null
  if (typeof window === 'undefined') return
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
        <div
          v-for="item in navItems"
          :key="item.to"
          class="console-nav-item nav-item"
          :class="{
            active: currentItem?.to === item.to,
            'nav-dragging': draggingTo === item.to,
            'drop-before': isDropTarget(item) && dropPosition === 'before',
            'drop-after': isDropTarget(item) && dropPosition === 'after',
          }"
          :data-nav-to="item.to"
          @click.capture="onNavLinkClick"
        >
          <RouterLink :to="item.to" class="nav-item-link">
            <svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
              <path :d="item.icon" />
            </svg>
            <span>{{ item.label }}</span>
          </RouterLink>
          <!-- 只有右侧手柄可发起拖拽；链接本身正常点击导航。键盘聚焦手柄后可用 ↑/↓ 移动一项。 -->
          <button
            type="button"
            class="nav-drag-handle"
            :aria-label="`拖拽调整「${item.label}」的顺序（也可按上下方向键）`"
            :title="`按住拖拽调整「${item.label}」的顺序`"
            @pointerdown="onHandlePointerDown(item, $event)"
            @keydown="onHandleKeydown(item, $event)"
            @click="onHandleClick"
          >
            <svg viewBox="0 0 24 24" width="14" height="14" fill="currentColor" aria-hidden="true">
              <circle cx="9" cy="6" r="1.6" />
              <circle cx="15" cy="6" r="1.6" />
              <circle cx="9" cy="12" r="1.6" />
              <circle cx="15" cy="12" r="1.6" />
              <circle cx="9" cy="18" r="1.6" />
              <circle cx="15" cy="18" r="1.6" />
            </svg>
          </button>
        </div>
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

/* 导航项由「链接 + 拖拽手柄」组成：整行仍由链接点击导航，手柄只负责排序（不再有导航设置面板）。 */
.admin-nav .nav-item {
  gap: var(--space-1);
  padding-right: var(--space-2);
  user-select: none;
}
.nav-item-link {
  flex: 1 1 auto;
  min-width: 0;
  display: flex;
  align-items: center;
  gap: var(--space-3);
  color: inherit;
  text-decoration: none;
}
.nav-item-link > span {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.nav-drag-handle {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
  width: 24px;
  height: 28px;
  margin: 0;
  padding: 0;
  border: none;
  border-radius: var(--radius-xs);
  background: transparent;
  color: var(--text-subtle);
  opacity: 0.55;
  cursor: grab;
  touch-action: none;
  transition:
    opacity var(--transition-fast),
    color var(--transition-fast),
    background var(--transition-fast);
}
.nav-drag-handle:hover,
.nav-item:hover .nav-drag-handle,
.nav-drag-handle:focus-visible {
  opacity: 1;
  color: var(--text-default);
  background: var(--bg-sunken);
}
.nav-drag-handle:active {
  cursor: grabbing;
}
.nav-drag-handle:focus-visible {
  outline: 2px solid var(--brand-500);
  outline-offset: 1px;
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
  /* 快捷入口在窄屏拼成横向一组，跟随侧栏横向滚动 */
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

</style>
