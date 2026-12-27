/**
 * 后台数据看板类型（与管理端 `/api/admin/analytics/*` 聚合接口对齐）。
 *
 * 口径边界（与 docs/数据分析与图表方案.md §2.3 一致）：
 *  - PV/UV/会话/有效阅读/读完/搜索点击率来自第一方匿名事件聚合；
 *  - 内容页签的 `historicalViewCount` / `historicalViewTotal` 是旧口径 Posts.ViewCount；
 *  - SEO 只含站内字段与 sitemap/robots/rss 状态，不含 Search Console/Bing/百度数据；
 *  - ops 的 Phase 3 项当前一律 false（待接入），不伪造 4xx/登录失败。
 */

export interface AnalyticsRangeDto {
  from: string
  to: string
  timezone: string
}

export interface AnalyticsMetricDto {
  key: string
  value: number
  previous: number | null
  deltaPercent: number | null
}

export interface AnalyticsRatesDto {
  validReadRate: number | null
  readCompleteRate: number | null
}

export interface AnalyticsTrendPointDto {
  date: string
  pv: number
  uv: number
  sessions: number
  postOpens: number
  validReads: number
  readsCompleted: number
}

export interface AnalyticsTopPostDto {
  postId: string | null
  slug: string | null
  title: string
  opens: number
  validReads: number
  readsCompleted: number
}

export interface AnalyticsSourceBreakdownDto {
  sourceType: string
  pv: number
  uv: number
}

export interface AnalyticsBreakdownDto {
  key: string | null
  pv: number
  uv: number
}

export interface AnalyticsOverviewDto {
  range: AnalyticsRangeDto
  timezone: string
  dataSince: string | null
  hasData: boolean
  comparisonAvailable: boolean
  previousRange: AnalyticsRangeDto | null
  metrics: AnalyticsMetricDto[]
  rates: AnalyticsRatesDto
  trendGranularity: string
  trend: AnalyticsTrendPointDto[]
  topPosts: AnalyticsTopPostDto[]
  sources: AnalyticsSourceBreakdownDto[]
}

export interface AnalyticsCampaignDto {
  utmSource: string | null
  utmMedium: string | null
  utmCampaign: string | null
  pv: number
  uv: number
}

export interface AnalyticsBotStatsDto {
  botPageViews: number
  humanPageViews: number
  botRatio: number | null
}

export interface AnalyticsTrafficDto {
  range: AnalyticsRangeDto
  timezone: string
  dataSince: string | null
  hasData: boolean
  sources: AnalyticsSourceBreakdownDto[]
  topSearchEngines: AnalyticsBreakdownDto[]
  topSocial: AnalyticsBreakdownDto[]
  topReferrers: AnalyticsBreakdownDto[]
  campaigns: AnalyticsCampaignDto[]
  bots: AnalyticsBotStatsDto
}

export interface AnalyticsGeoCountryDto {
  country: string | null
  pv: number
  uv: number
}

export interface AnalyticsGeoRegionDto {
  country: string | null
  region: string | null
  pv: number
  uv: number
}

export interface AnalyticsGeoCityDto {
  country: string | null
  region: string | null
  city: string | null
  pv: number
  uv: number
}

export interface AnalyticsGeoDto {
  countries: AnalyticsGeoCountryDto[]
  regions: AnalyticsGeoRegionDto[]
  cities: AnalyticsGeoCityDto[]
}

export interface AnalyticsNewVsReturningDto {
  newVisitors: number
  returningVisitors: number
  newRatio: number | null
  windowDays: number
  fullHistoryAvailable: boolean
}

export interface AnalyticsActiveHourDto {
  weekday: number
  hour: number
  pv: number
}

export interface AnalyticsDwellBucketDto {
  bucket: string
  minMs: number
  maxMs: number | null
  count: number
}

export interface AnalyticsReadingFunnelDto {
  opens: number
  validReads: number
  readsCompleted: number
  validReadRate: number | null
  readCompleteRate: number | null
}

export interface AnalyticsAudienceDto {
  range: AnalyticsRangeDto
  timezone: string
  dataSince: string | null
  hasData: boolean
  devices: AnalyticsBreakdownDto[]
  browsers: AnalyticsBreakdownDto[]
  os: AnalyticsBreakdownDto[]
  geo: AnalyticsGeoDto
  newVsReturning: AnalyticsNewVsReturningDto
  activeHours: AnalyticsActiveHourDto[]
  dwellBuckets: AnalyticsDwellBucketDto[]
  readingFunnel: AnalyticsReadingFunnelDto
  validReadDwellMedianMs: number | null
  validReadDwellAverageMs: number | null
}

export interface AnalyticsTopQueryDto {
  query: string
  count: number
  zeroResultCount: number
}

export interface AnalyticsQueryCountDto {
  query: string
  count: number
}

export interface AnalyticsRecentSearchDto {
  searchId: string | null
  query: string
  resultCount: number | null
  occurredAt: string
  path: string | null
}

export interface AnalyticsSearchDto {
  range: AnalyticsRangeDto
  timezone: string
  dataSince: string | null
  hasData: boolean
  totalSearches: number
  searchesWithResults: number
  zeroResultSearches: number
  zeroResultRate: number | null
  searchesWithClick: number
  clickRate: number | null
  topQueries: AnalyticsTopQueryDto[]
  zeroResultQueries: AnalyticsQueryCountDto[]
  recentSearches: AnalyticsRecentSearchDto[]
}

export interface AnalyticsVisitItemDto {
  id: number
  eventId: string
  eventType: string
  occurredAt: string
  clientAt: string | null
  viewId: string | null
  visitorId: string
  routeName: string
  targetType: string | null
  targetId: string | null
  targetSlug: string | null
  path: string | null
  searchId: string | null
  sourceType: string
  sourceDetail: string | null
  referrerHost: string | null
  referrerUrl: string | null
  utmSource: string | null
  utmMedium: string | null
  utmCampaign: string | null
  utmTerm: string | null
  utmContent: string | null
  deviceType: string
  browser: string
  os: string
  isBot: boolean
  ipAddress: string | null
  country: string | null
  region: string | null
  city: string | null
  dwellMs: number | null
  maxScrollPercent: number | null
  properties: unknown
}

export interface AnalyticsVisitsDto {
  range: AnalyticsRangeDto
  timezone: string
  dataSince: string | null
  hasData: boolean
  page: number
  pageSize: number
  total: number
  items: AnalyticsVisitItemDto[]
}

/* ------------------------------------------------------------------ 内容（现有数据对象） */

export interface ContentStockDto {
  publishedCount: number
  draftCount: number
  totalWordCount: number
  averageWordCount: number
  siteDays: number
  categoryCount: number
  tagCount: number
  collectionCount: number
  authorCount: number
  userCount: number
  activeUserCount: number
  adminUserCount: number
  authorUserCount: number
  /** 旧口径：Posts.ViewCount 汇总（仅已发布文章），不能与新事件 PV/阅读相加 */
  historicalViewTotal: number
  publishedInRange: number
}

export interface MonthlyPublishingDto {
  month: string
  publishedCount: number
}

export interface ContentTaxonomyDto {
  id: string
  name: string
  slug: string
  publishedPostCount: number
}

export interface ContentCollectionDto {
  id: string
  title: string
  slug: string
  isPublished: boolean
  sortOrder: number
  publishedPostCount: number
  draftPostCount: number
  lastPostAt: string | null
}

export interface ContentAuthorDto {
  id: string
  name: string
  publishedCount: number
  draftCount: number
  totalWordCount: number
  lastPublishedAt: string | null
}

export interface ContentTopPostDto {
  id: string
  title: string
  slug: string
  categoryName: string | null
  tags: string[]
  historicalViewCount: number
  wordCount: number
  publishedAt: string | null
}

export interface ContentPostListItemDto {
  id: string
  title: string
  slug: string
  categoryName: string | null
  historicalViewCount: number
  wordCount: number
  publishedAt: string | null
}

export interface ContentStalePostDto {
  id: string
  title: string
  slug: string
  categoryName: string | null
  publishedAt: string | null
  updatedAt: string | null
  lastActivityAt: string
  daysSinceUpdate: number
  historicalViewCount: number
}

export interface ContentDraftItemDto {
  id: string
  title: string
  slug: string
  createdAt: string
  updatedAt: string | null
  lastActivityAt: string
  ageDays: number
  wordCount: number
}

export interface ContentUnusedTagDto {
  id: string
  name: string
  slug: string
}

export interface DashboardContentDto {
  range: AnalyticsRangeDto
  timezone: string
  generatedAt: string
  stock: ContentStockDto
  monthlyPublishing: MonthlyPublishingDto[]
  categories: ContentTaxonomyDto[]
  tags: ContentTaxonomyDto[]
  collections: ContentCollectionDto[]
  authors: ContentAuthorDto[]
  topPosts: ContentTopPostDto[]
  zeroViewCount: number
  zeroViewPosts: ContentPostListItemDto[]
  staleCount: number
  staleMonths: number
  stalePosts: ContentStalePostDto[]
  drafts: ContentDraftItemDto[]
  unusedTags: ContentUnusedTagDto[]
  listLimit: number
  historicalViewsNote: string
}

/* ------------------------------------------------------------------ 站内 SEO（无 GSC） */

export interface SeoIssuePostDto {
  id: string
  title: string
  slug: string
  publishedAt: string | null
}

export interface SeoSlugIssueDto {
  id: string
  name: string
  slug: string
}

export interface SeoPostAuditDto {
  publishedCount: number
  /** 仍为 fallback 占位形态（post-{12位hex}）的已发布文章数；不是「缺 slug」 */
  fallbackSlugCount: number
  fallbackSlug: SeoIssuePostDto[]
  missingSeoTitleCount: number
  missingSeoTitle: SeoIssuePostDto[]
  missingMetaDescriptionCount: number
  missingMetaDescription: SeoIssuePostDto[]
  missingOgImageCount: number
  missingOgImage: SeoIssuePostDto[]
}

export interface SeoSlugAuditDto {
  categoryCount: number
  /** 分类仍为 category-{12位hex} 占位 slug 的数量/列表 */
  categoriesFallbackSlug: number
  categoriesFallbackSlugList: SeoSlugIssueDto[]
  tagCount: number
  /** 标签仍为 tag-{12位hex} 占位 slug 的数量/列表 */
  tagsFallbackSlug: number
  tagsFallbackSlugList: SeoSlugIssueDto[]
  collectionCount: number
  /** 专栏没有自动 fallback，仍按 slug 缺失检查（正常为 0） */
  collectionsMissingSlug: number
  collectionsMissingSlugList: SeoSlugIssueDto[]
}

export interface SeoSiteSettingsDto {
  siteName: string
  siteDescriptionConfigured: boolean
  defaultOgImageConfigured: boolean
  verificationGoogleConfigured: boolean
  verificationBingConfigured: boolean
  verificationBaiduConfigured: boolean
}

export interface SitemapStatusDto {
  urlCount: number
  staticPageCount: number
  collectionUrlCount: number
  categoryUrlCount: number
  tagUrlCount: number
  postUrlCount: number
  lastModified: string | null
}

export interface SeoLinksDto {
  siteBaseUrl: string | null
  sitemap: string
  robots: string
  rss: string
}

export interface DashboardSeoDto {
  generatedAt: string
  links: SeoLinksDto
  site: SeoSiteSettingsDto
  posts: SeoPostAuditDto
  taxonomies: SeoSlugAuditDto
  sitemap: SitemapStatusDto
  listLimit: number
}

/* ------------------------------------------------------------------ 运维与安全（Phase 3 占位） */

export interface PipelineHealthDto {
  totalEventCount: number
  earliestEventAt: string | null
  latestEventAt: string | null
  eventsInRange: number
  bots: AnalyticsBotStatsDto
  retentionDays: number
  dataSince: string | null
  hasData: boolean
}

export interface OpsAccountsDto {
  total: number
  active: number
  disabled: number
  admins: number
  authors: number
  latestLoginAt: string | null
}

export interface OpsExternalLoginDto {
  provider: string
  bindingCount: number
  lastLoginAt: string | null
}

export interface OpsAuthorLinksDto {
  authorCount: number
  linkedAuthorCount: number
  authorsWithoutAccount: number
}

export interface OpsNotAvailableDto {
  requestMetrics: boolean
  securityEvents: boolean
  seoRouteEvents: boolean
  auditLogs: boolean
  phase: string
}

export interface DashboardOpsDto {
  range: AnalyticsRangeDto
  timezone: string
  generatedAt: string
  dataSince: string | null
  hasData: boolean
  pipeline: PipelineHealthDto
  accounts: OpsAccountsDto
  externalLogins: OpsExternalLoginDto[]
  authorLinks: OpsAuthorLinksDto
  notAvailable: OpsNotAvailableDto
}
