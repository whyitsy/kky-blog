import { defineStore } from 'pinia'
import { getSiteConfig, getSiteStats, getSocialLinks } from '@/api/site'
import type { SiteConfigDto, SiteStatsDto, SocialLinkDto } from '@/types'

/**
 * 站点配置 / 社交链接 / Footer 统计（缓存于 store，全站只拉一次）。
 *
 * SSR 守卫在渲染前用 `ensureLoadedStrict` 一次拉齐并序列化给客户端；
 * 浏览器侧 `ensureLoaded` 保持原行为（单项失败降级，不阻塞页面）。
 */
export interface SiteSnapshot {
  config: SiteConfigDto | null
  socialLinks: SocialLinkDto[]
  stats: SiteStatsDto | null
  loaded: boolean
}

export const useSiteStore = defineStore('site', {
  state: () => ({
    config: null as SiteConfigDto | null,
    socialLinks: [] as SocialLinkDto[],
    stats: null as SiteStatsDto | null,
    loaded: false,
  }),
  actions: {
    /** 浏览器/兼容旧行为：任一请求失败都降级为空值，不抛出 */
    async ensureLoaded() {
      if (this.loaded) return
      const [config, socialLinks, stats] = await Promise.all([
        getSiteConfig().catch(() => null),
        getSocialLinks().catch(() => [] as SocialLinkDto[]),
        getSiteStats().catch(() => null),
      ])
      this.config = config
      this.socialLinks = socialLinks
      this.stats = stats
      this.loaded = true
    },
    /**
     * SSR 严格加载：任一公开只读接口失败都抛出，由路由守卫/渲染入口转成 5xx
     * （后端故障时不能渲染 200 的「空壳」页面）。
     */
    async ensureLoadedStrict() {
      if (this.loaded) return
      const [config, socialLinks, stats] = await Promise.all([
        getSiteConfig(),
        getSocialLinks(),
        getSiteStats(),
      ])
      this.config = config
      this.socialLinks = socialLinks
      this.stats = stats
      this.loaded = true
    },
    /** 用 SSR 序列化快照恢复（浏览器 hydrate 首屏不再重复请求） */
    hydrate(snapshot: Partial<SiteSnapshot> | null | undefined) {
      if (!snapshot) return
      this.config = snapshot.config ?? null
      this.socialLinks = snapshot.socialLinks ?? []
      this.stats = snapshot.stats ?? null
      this.loaded = snapshot.loaded === true
    },
    /** 浏览量等数据会变化，Footer 需要时可刷新 */
    async refreshStats() {
      this.stats = await getSiteStats().catch(() => this.stats)
    },
    /** 管理端改完站点配置 / 社交链接后强制重新拉取，避免全站沿用旧配置 */
    async refreshAll() {
      this.loaded = false
      await this.ensureLoaded()
    },
  },
})
