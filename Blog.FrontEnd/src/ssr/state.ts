import type { RouteDataEntry } from './types.ts'

/** 序列化进 HTML 的首屏状态（公开数据，无 token/密钥） */
export interface BootstrapState {
  site: {
    config: unknown
    socialLinks: unknown[]
    stats: unknown
    loaded: boolean
  }
  pageData: Record<string, RouteDataEntry>
  runtime: {
    publicBaseUrl: string
    visualSeed: number
    nowIso: string
  }
  theme: {
    themeId: string
    modeId: string
  }
}

/**
 * 安全序列化：转义 `<`/`>`/`&` 与 U+2028/2029，防止内容里的 `</script>` 提前闭合内联脚本。
 * 输出仍是合法 JSON（可被 JSON.parse 还原）。
 */
export function serializeBootstrapState(state: BootstrapState): string {
  return JSON.stringify(state)
    .replace(/</g, '\\u003c')
    .replace(/>/g, '\\u003e')
    .replace(/&/g, '\\u0026')
    .replace(/\u2028/g, '\\u2028')
    .replace(/\u2029/g, '\\u2029')
}
