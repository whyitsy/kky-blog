/**
 * 浏览器端水合决策（纯函数，Node 单测直接导入）。
 *
 * 服务端按请求 Cookie 的主题渲染 HTML，并在首屏状态里带回实际渲染的 theme；
 * 浏览器端按 Cookie > localStorage > 默认值解析出当前主题：
 *   · 两者一致 → 用 createSSRApp hydrate，首屏 DOM 完全复用；
 *   · 不一致（典型：旧版只有 localStorage 的用户，本次 SSR 仍按默认主题渲染）→
 *     用 createApp 客户端接管渲染（数据仍复用 SSR 首屏状态），避免 hydration mismatch；
 *     内联脚本已把 localStorage 迁移写回 Cookie，下一次请求服务端就会按同一主题渲染。
 *   · 没有 SSR 首屏状态（后台 SPA fallback / 本地 vite dev）→ 纯客户端渲染。
 */
export interface ThemePreferencePair {
  themeId: string
  modeId: string
}

export interface ClientHydrationDecision {
  hydrate: boolean
  theme: ThemePreferencePair
}

export function resolveClientHydration(
  ssrTheme: Partial<ThemePreferencePair> | null | undefined,
  browserTheme: ThemePreferencePair,
): ClientHydrationDecision {
  const hasSsrTheme = Boolean(ssrTheme?.themeId && ssrTheme?.modeId)
  if (
    hasSsrTheme &&
    ssrTheme?.themeId === browserTheme.themeId &&
    ssrTheme?.modeId === browserTheme.modeId
  ) {
    return {
      hydrate: true,
      theme: { themeId: ssrTheme!.themeId!, modeId: ssrTheme!.modeId! },
    }
  }
  return { hydrate: false, theme: browserTheme }
}
