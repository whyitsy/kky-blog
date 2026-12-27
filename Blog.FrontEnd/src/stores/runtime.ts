import { defineStore } from 'pinia'

/**
 * SSR 注入的运行时配置（公开且无敏感信息）：
 *   · publicBaseUrl：SITE_PUBLIC_BASE_URL（canonical / OG 绝对 URL；生产为 https://www.kkynet.site）
 *   · visualSeed：服务端每请求随机一次的视觉随机种子（首屏/内容背景图），客户端 hydrate 复用避免 mismatch
 *   · nowIso：服务端渲染时刻（墨纸头版日期/期号等），客户端 hydrate 复用避免跨时区/跨日 mismatch
 *
 * 纯 SPA（后台、本地 vite dev）下由客户端入口用 window.location.origin / 当前时间初始化。
 */
export const useRuntimeStore = defineStore('runtime', {
  state: () => ({
    publicBaseUrl: '',
    visualSeed: 0,
    nowIso: '',
    hydratedFromSsr: false,
  }),
  actions: {
    hydrate(input: {
      publicBaseUrl?: string
      visualSeed?: number
      nowIso?: string
      hydratedFromSsr?: boolean
    }) {
      this.publicBaseUrl = input.publicBaseUrl ?? ''
      this.visualSeed = Number.isFinite(input.visualSeed) ? Number(input.visualSeed) : 0
      this.nowIso = input.nowIso ?? ''
      this.hydratedFromSsr = input.hydratedFromSsr === true
    },
  },
})
