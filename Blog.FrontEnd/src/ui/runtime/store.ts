import { computed, ref, watch, type Component, type ComputedRef } from 'vue'
import { defineStore } from 'pinia'
import {
  MODE_COOKIE_NAME,
  THEME_COOKIE_NAME,
  parseCookieHeader,
  readClientCookie,
  serializeUiCookie,
} from '@/utils/cookies'
import type { PageId } from '../contracts/pages'
import {
  getDefaultTheme,
  getTheme,
  listThemes,
  resolvePageComponent,
  resolveShell,
} from './registry'
import type { ThemeMode } from './types'

/**
 * 主题状态。
 *
 * 持久化键必须与 `index.html` 的内联首屏脚本保持一致（两处都写死字符串，
 * 因为内联脚本在模块加载前执行，不能 import）：
 *   - `blog-ui-theme`：主题 id
 *   - `blog-ui-mode`：配色模式 id
 *
 * DOM 契约：`<html data-ui-theme="aurora" data-color-mode="dark">`
 */
export const THEME_STORAGE_KEY = 'blog-ui-theme'
export const MODE_STORAGE_KEY = 'blog-ui-mode'

function readStorage(key: string): string {
  try {
    if (typeof window === 'undefined') return ''
    return localStorage.getItem(key) ?? ''
  } catch {
    return ''
  }
}

function writeStorage(key: string, value: string): void {
  try {
    if (typeof window !== 'undefined') localStorage.setItem(key, value)
  } catch {
    /* 隐私模式下 localStorage 可能不可写；主题仍在本次会话内生效 */
  }
}

function writePreferenceCookie(name: string, value: string): void {
  try {
    if (typeof document === 'undefined') return
    const secure = typeof location !== 'undefined' && location.protocol === 'https:'
    document.cookie = serializeUiCookie(name, value, secure)
  } catch {
    /* Cookie 不可写时仍以本次会话内存状态生效 */
  }
}

/**
 * 初始主题/模式解析顺序（SSR 与浏览器保持同一规则）：
 *   Cookie（SSR 可见）> localStorage（旧版本迁移兼容）> 构建期 env 默认值。
 * 服务端没有 Cookie 时落到构建期默认值；客户端 hydration 由 SSR 注入的主题快照
 * 通过 `setPreference` 覆盖，保证首屏服务端/客户端组件一致。
 */
function initialThemeId(): string {
  const fromEnv = import.meta.env.VITE_DEFAULT_THEME
  const candidates = [
    readClientCookie(THEME_COOKIE_NAME),
    readStorage(THEME_STORAGE_KEY),
    fromEnv,
  ]
  for (const candidate of candidates) {
    const theme = getTheme(candidate)
    if (theme) return theme.id
  }
  return getDefaultTheme().id
}

function initialModeId(themeId: string): string {
  const theme = getTheme(themeId) ?? getDefaultTheme()
  const fromEnv = import.meta.env.VITE_DEFAULT_COLOR_MODE
  const candidates = [
    readClientCookie(MODE_COOKIE_NAME),
    readStorage(MODE_STORAGE_KEY),
    fromEnv,
  ]
  for (const candidate of candidates) {
    if (candidate && theme.modes.some((m) => m.id === candidate)) return candidate
  }
  return theme.defaultMode
}

export const useThemeStore = defineStore('ui-theme', () => {
  const themeId = ref(initialThemeId())
  const modeId = ref(initialModeId(themeId.value))

  /** 当前主题插件（localStorage 里的 id 失效时回退默认主题） */
  const theme = computed(() => getTheme(themeId.value) ?? getDefaultTheme())
  const modes = computed<ThemeMode[]>(() => theme.value.modes)
  const mode = computed<ThemeMode>(
    () => modes.value.find((m) => m.id === modeId.value) ?? modes.value[0]!,
  )
  /** 当前配色是否亮色（Giscus 等第三方组件需要） */
  const isLight = computed(() => mode.value.scheme === 'light')
  const themes = computed(() => listThemes())
  const shell = computed<Component>(() => resolveShell(theme.value))

  /** 外部主题插件的运行时 CSS：注册时给了 css 字符串才注入 */
  let injectedStyle: HTMLStyleElement | null = null
  function syncPluginCss(): void {
    if (!theme.value.css) {
      injectedStyle?.remove()
      injectedStyle = null
      return
    }
    if (!injectedStyle) {
      injectedStyle = document.createElement('style')
      injectedStyle.dataset.uiThemeCss = theme.value.id
      document.head.appendChild(injectedStyle)
    }
    injectedStyle.dataset.uiThemeCss = theme.value.id
    injectedStyle.textContent = theme.value.css
  }

  /**
   * 把当前主题/模式写到 <html>；index.html 首屏脚本会先执行一次同样的写入。
   * SSR 阶段没有 document：直接 no-op（服务端模板/html 属性由 SSR 入口按 Cookie 写好）。
   */
  function apply(): void {
    if (typeof document === 'undefined') return
    const root = document.documentElement
    root.dataset.uiTheme = theme.value.id
    root.dataset.colorMode = mode.value.id
    // 让原生控件（滚动条、表单、日期选择器）跟随亮暗
    root.style.colorScheme = mode.value.scheme
    syncPluginCss()
  }

  /** 仅同步内存状态（SSR 初始化 / hydration 用，不写存储、不触碰 DOM） */
  function setPreference(nextThemeId: string, nextModeId?: string): void {
    const next = getTheme(nextThemeId)
    if (!next) return
    themeId.value = next.id
    if (nextModeId && next.modes.some((m) => m.id === nextModeId)) {
      modeId.value = nextModeId
    } else if (!next.modes.some((m) => m.id === modeId.value)) {
      modeId.value = next.defaultMode
    }
  }

  /** 把当前主题/模式同时写入 localStorage 与第一方可读 Cookie（Cookie 供 SSR 按同一主题渲染） */
  function persist(): void {
    writeStorage(THEME_STORAGE_KEY, themeId.value)
    writeStorage(MODE_STORAGE_KEY, modeId.value)
    writePreferenceCookie(THEME_COOKIE_NAME, themeId.value)
    writePreferenceCookie(MODE_COOKIE_NAME, modeId.value)
  }

  /** 切换主题；当前配色在新主题里不存在时落到新主题默认模式 */
  function setTheme(id: string): void {
    const next = getTheme(id)
    if (!next) return
    themeId.value = next.id
    if (!next.modes.some((m) => m.id === modeId.value)) {
      modeId.value = next.defaultMode
    }
    persist()
    apply()
  }

  function setMode(id: string): void {
    if (!modes.value.some((m) => m.id === id)) return
    modeId.value = id
    persist()
    apply()
  }

  /** 在同一个主题的亮/暗模式间轮换（给导航栏的快捷切换用） */
  function toggleScheme(): void {
    const light = modes.value.find((m) => m.scheme === 'light')
    const dark = modes.value.find((m) => m.scheme === 'dark')
    const next = isLight.value ? dark : light
    if (next) setMode(next.id)
  }

  // 其它地方直接改 ref（如 devtools）时也保证 DOM 同步
  watch([theme, mode], apply)

  return {
    themeId,
    modeId,
    theme,
    themes,
    modes,
    mode,
    isLight,
    shell,
    apply,
    persist,
    setPreference,
    setTheme,
    setMode,
    toggleScheme,
  }
})

/**
 * 服务端按请求 Cookie 解析主题/模式（只能读 Cookie，不读 localStorage）。
 * 非法/缺失时回退构建期默认主题与默认模式，保证 SSR 不会渲染出未注册主题。
 */
export function resolveServerThemePreference(cookieHeader: string | null | undefined): {
  themeId: string
  modeId: string
} {
  const cookies = parseCookieHeader(cookieHeader)
  const fromEnvTheme = import.meta.env.VITE_DEFAULT_THEME
  let themeId = getDefaultTheme().id
  for (const candidate of [cookies[THEME_COOKIE_NAME], fromEnvTheme]) {
    const theme = getTheme(candidate)
    if (theme) {
      themeId = theme.id
      break
    }
  }
  const theme = getTheme(themeId) ?? getDefaultTheme()
  const fromEnvMode = import.meta.env.VITE_DEFAULT_COLOR_MODE
  let modeId = theme.defaultMode
  for (const candidate of [cookies[MODE_COOKIE_NAME], fromEnvMode]) {
    if (candidate && theme.modes.some((m) => m.id === candidate)) {
      modeId = candidate
      break
    }
  }
  return { themeId, modeId }
}

/**
 * 浏览器端解析当前主题偏好：Cookie > localStorage（旧版迁移）> 构建期默认值。
 * 客户端入口用它和 SSR 注入的主题快照比较，决定 hydrate 还是客户端接管渲染。
 */
export function resolveBrowserThemePreference(): { themeId: string; modeId: string } {
  const themeId = initialThemeId()
  return { themeId, modeId: initialModeId(themeId) }
}

/** 当前主题的某个页面组件；未实现（且继承链也没有）时返回 null */
export function useThemePage(page: PageId): ComputedRef<Component | null> {
  const store = useThemeStore()
  return computed(() => resolvePageComponent(store.theme, page))
}
