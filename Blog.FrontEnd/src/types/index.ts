/** 与后端 DTO 对齐的类型定义 */

export interface ApiResponse<T> {
  code: number
  message: string
  data: T
}

export interface PagedResult<T> {
  items: T[]
  /** 后端 PagedResult.Total -> total */
  total: number
  page: number
  pageSize: number
  totalPages: number
}

export interface TagDto {
  id: string
  name: string
  /** 规范 URL 中的 slug（用于 /tags/{slug}） */
  slug: string
  postCount: number
  version: number
}

export interface CategoryDto {
  id: string
  name: string
  /** 规范 URL 中的 slug（用于 /categories/{slug}） */
  slug: string
  postCount: number
  version: number
}

export interface PostListItemDto {
  id: string
  title: string
  /** 规范 URL 中的 slug（用于 /post/{slug}；埋点 targetSlug 也使用它） */
  slug: string
  summary: string
  coverImage: string
  categoryId: string | null
  categoryName: string | null
  /** 所属分类的 slug；无分类或尚未回填时为 null */
  categorySlug: string | null
  tags: TagDto[]
  /** 所属专栏（管理列表展示归属；公开卡片暂不使用） */
  collections: CollectionBriefDto[]
  publishedAt: string | null
  viewCount: number
}

export interface PostDetailDto {
  id: string
  title: string
  /** 规范 URL 中的 slug（用于 /post/{slug}；埋点 targetSlug 也使用它） */
  slug: string
  content: string
  summary: string
  coverImage: string
  /** SEO 标题（可空，缺省回退为文章标题） */
  seoTitle: string | null
  /** Meta 描述（可空，缺省回退摘要/正文纯文本） */
  metaDescription: string | null
  /** OG 分享图（可空，仅本站媒体地址，缺省回退封面/站点默认图） */
  ogImage: string | null
  categoryId: string | null
  categoryName: string | null
  /** 所属分类的 slug；无分类或尚未回填时为 null */
  categorySlug: string | null
  tags: TagDto[]
  /** 所属专栏（一篇文章可属于多个），按专栏内排序 */
  collections: CollectionBriefDto[]
  authorId: string
  authorName: string
  authorAvatar: string
  /** 创建者账号 id（归属校验用，后端已返回） */
  createdByUserId: string | null
  publishedAt: string | null
  updatedAt: string | null
  viewCount: number
  wordCount: number
  version: number
}

export interface ArchiveItemDto {
  id: string
  title: string
  /** 规范 URL 中的 slug（归档条目同样需要 /post/{slug}；埋点 targetSlug 也使用它） */
  slug: string
  publishedAt: string
}

export interface ArchiveGroupDto {
  year: number
  month: number
  items: ArchiveItemDto[]
}

/**
 * 归档分页响应（`GET /api/posts/archives/paged`）。
 * 一页 = 若干个月份组（按年份降序 / 月份降序），只含已发布文章。
 */
export interface ArchivePageDto {
  /** 全部已发布文章数（不是当前页文章数） */
  totalPosts: number
  /** 全部月份组数 */
  totalGroups: number
  page: number
  pageSize: number
  hasMore: boolean
  groups: ArchiveGroupDto[]
}

/** 站点配置的 Key 常量，与后端 SiteConfigKeys 对齐 */
export const SiteConfigKey = {
  SiteName: 'SiteName',
  LogoName: 'LogoName',
  SiteLogo: 'SiteLogo',
  HeroSubtitles: 'HeroSubtitles',
  FoundingDate: 'FoundingDate',
  HeroBackground: 'HeroBackground',
  ContentBackground: 'ContentBackground',
  SiteDescription: 'SiteDescription',
  SiteDefaultOgImage: 'SiteDefaultOgImage',
  SiteVerificationGoogle: 'SiteVerificationGoogle',
  SiteVerificationBing: 'SiteVerificationBing',
  SiteVerificationBaidu: 'SiteVerificationBaidu',
} as const

export type SiteConfigKeyValue = (typeof SiteConfigKey)[keyof typeof SiteConfigKey]

export interface SiteConfigDto {
  siteName: string
  /** 导航栏 Logo 圆点里的文字（1~2 字符），与 siteName 分开配置；缺省 "k" */
  logoName: string
  /** 自定义 Logo 图片地址（仅本站上传）；为空表示未设置，回退到「渐变圆点 + logoName」 */
  siteLogo: string | null
  heroSubtitles: string[]
  /**
   * 首屏背景图（多张）。每次进入首屏随机展示一张；为空则使用内置渐变背景。
   * 后端 Value 存 JSON 数组（Key 名保持单数是为了不动已有的配置行）。
   */
  heroBackgrounds: string[]
  /**
   * 内容背景图（多张）。独立于首屏背景图，用于 Hero 下方 / 各内页的整页背景；
   * 每次进入随机展示一张；为空则只显示主题底纹与装饰。
   */
  contentBackgrounds: string[]
  foundingDate: string | null
  /** 站点默认描述（首页/列表页元数据；可空） */
  siteDescription: string | null
  /** 站点默认 OG 图（仅本站媒体地址；可空） */
  siteDefaultOgImage: string | null
  /** 站长平台验证码（写入对应 meta 标签；可空） */
  siteVerificationGoogle: string | null
  siteVerificationBing: string | null
  siteVerificationBaidu: string | null
  /** 各配置项当前的乐观锁版本号（Key -> Version）；缺失的 Key 表示尚未创建，保存时版本号传 0 */
  versions: Record<string, number>
}

export interface SocialLinkDto {
  id: string
  name: string
  icon: string
  url: string
  sortOrder: number
  isVisible: boolean
  version: number
}

/** 社交链接批量保存请求体（Id/Version 为空表示新增） */
export interface UpsertSocialLinkPayload {
  id?: string | null
  name: string
  icon: string
  url: string
  sortOrder: number
  isVisible: boolean
  version?: number | null
}

export interface SiteStatsDto {
  siteDays: number
  totalPosts: number
  totalWords: number
  totalViews: number
  tagCount: number
  categoryCount: number
}

export interface AuthorDto {
  id: string
  name: string
  email: string
  avatar: string
  bio: string
  createdAt: string
  version: number
}

/** 更新博主资料请求体 */
export interface UpdateAuthorPayload {
  name: string
  email: string
  bio: string
  avatar: string
  /**
   * 乐观锁版本号。**刻意允许缺失**：调用方拿不到真实版本号时不要编一个，
   * 让它缺着发出去 —— 后端会按「缺少合法的版本号」返回 4001。
   * （编一个假版本号更危险：万一碰巧对上了，反而绕过了乐观锁。）
   */
  version?: number
}

export interface PostQuery {
  page?: number
  pageSize?: number
  categoryId?: string
  tagId?: string
  keyword?: string
  /** 按专栏过滤 */
  collectionId?: string
  /** 按作者过滤 */
  authorId?: string
  /**
   * 按发布状态过滤：true 只看已发布，false 只看草稿，不传不按状态筛。
   * 只在 includeUnpublished 已决定的可见范围内收窄：includeUnpublished 为 false 时
   * 传 false 会得到空集（服务端保证不会因此返回草稿）。
   */
  published?: boolean
  /** 管理后台使用，true 时包含草稿（需登录，Author 角色只能看到自己的） */
  includeUnpublished?: boolean
  /** 作者工作区：只看自己创建的文章 */
  mine?: boolean
}

/** 创建/更新文章请求体（与后端 CreatePostRequest / UpdatePostRequest 对齐） */
export interface PostPayload {
  title: string
  content: string
  /** 留空则后端自动取正文前 50 字；填写则以填写内容为准 */
  summary: string
  coverImage: string
  categoryId: string | null
  tagIds: string[]
  /** 所属专栏 id 集合（多对多）；不传表示不改动关联 */
  collectionIds: string[]
  /** 创建时可指定是否立即发布；更新时未使用，发布/下架走单独接口 */
  publish?: boolean
  /** 更新时必须携带版本号（由 PostDetailDto.version 提供），创建时可省略 */
  version?: number
  /**
   * 规范 URL 中的 slug（可选）。
   * 创建时留空由后端生成（DeepSeek → 确定性 fallback）；更新时留空保留原 slug。
   * 显式填写须符合 `^[a-z0-9]+(?:-[a-z0-9]+)*$` 且不超过 200 字符。
   */
  slug?: string
  /** SEO 标题（可选；更新时传空字符串表示清空，传 undefined 表示保留原值） */
  seoTitle?: string
  /** Meta 描述（可选；更新时传空字符串表示清空，传 undefined 表示保留原值） */
  metaDescription?: string
  /** OG 图（可选；仅本站媒体地址；更新时传空字符串表示清空，传 undefined 表示保留原值） */
  ogImage?: string
}

/** 分类/标签创建与更新请求体（slug 可选：留空由后端生成 / 更新时保留原值） */
export interface TaxonomyPayload {
  name: string
  slug?: string
}

/** 管理端 slug 回填结果（`POST /api/admin/seo/backfill-slugs`） */
export interface SlugBackfillResultDto {
  postsUpdated: number
  categoriesUpdated: number
  tagsUpdated: number
  totalUpdated: number
  /** 处理完本次 limit 后仍为占位形态（fallback）的剩余条数 */
  postsRemaining: number
  categoriesRemaining: number
  tagsRemaining: number
  totalRemaining: number
  /** 本次每类最多处理的条数 */
  limit: number
}

/* ------------------------------------------------------------------ 认证 */
/**
 * 账号角色。只有两档：
 *  - Admin：站点管理员，管理全部内容、账号、作者与站点配置
 *  - Author：内容作者，只能管理自己的文章与个人资料
 */
export type UserRole = 'Admin' | 'Author'

/**
 * 当前登录用户。与后端 CurrentUserDto / UserDto 对齐。
 * **绝不含 PasswordHash**：后端 DTO 从不返回凭据字段。
 */
export interface AuthUser {
  id: string
  email: string
  role: UserRole
  isActive: boolean
  /** 关联的署名对象（Author）Id，可为 null（如管理员账号未关联作者） */
  authorId: string | null
  /** 关联作者名，用于界面上显示「我」的身份 */
  authorName: string | null
  lastLoginAt: string | null
}

export interface LoginRequest {
  email: string
  password: string
}

/** 登录响应：只发 Access Token，无 Refresh Token */
export interface LoginResponse {
  token: string
  expiresAt: string
  role: UserRole
  user: AuthUser
}

/* --------------------------------------------------------- 第三方登录 */
/** 后端 ExternalAuthProvider 的字符串形式 */
export type ExternalAuthProvider = 'GitHub' | 'Feishu'

/** 登录页可见的 provider 能力；不含任何密钥 */
export interface ExternalAuthProviderInfo {
  provider: ExternalAuthProvider
  displayName: string
  supportsQr: boolean
}

/** 管理员绑定状态；只含平台 + 时间，不含第三方资料 */
export interface ExternalAuthBinding {
  provider: ExternalAuthProvider
  displayName: string
  boundAt: string
  lastLoginAt: string | null
}

/* ------------------------------------------------------------------ 专栏 */
/**
 * 专栏：把多篇文章组织成一个系列。
 * 与分类的区别：分类是单值归类（一篇文章一个分类），专栏是系列组织，
 * 且**一篇文章可属于多个专栏**（多对多）。
 */
/** 文章详情里回带的专栏简要信息 */
export interface CollectionBriefDto {
  id: string
  title: string
  slug: string
}

export interface CollectionDto {
  id: string
  title: string
  slug: string
  description: string
  coverImage: string
  sortOrder: number
  isPublished: boolean
  /** 只统计已发布文章 */
  postCount: number
  version: number
}

/** 专栏内的文章条目（按专栏内 SortOrder） */
export interface CollectionPostItemDto {
  id: string
  title: string
  /** 规范 URL 中的 slug（专栏内文章同样链接到 /post/{slug}；埋点 targetSlug 也使用它） */
  slug: string
  summary: string
  coverImage: string
  publishedAt: string | null
  viewCount: number
  sortOrder: number
}

export interface CollectionDetailDto extends CollectionDto {
  posts: CollectionPostItemDto[]
}

/**
 * 专栏详情分页响应（`GET /api/collections/{slug}/paged`）：
 * 专栏元信息 + 当前页文章（按专栏内 SortOrder 升序，只含已发布文章）。
 */
export interface CollectionDetailPagedDto {
  collection: CollectionDto
  posts: PagedResult<CollectionPostItemDto>
}

export interface CollectionPayload {
  title: string
  slug: string
  description: string
  coverImage: string
  sortOrder: number
  isPublished: boolean
  /** 更新时必须携带（乐观锁） */
  version?: number
}

/** 后台数据看板（`/api/admin/analytics/*`）类型，单独成文件避免主类型文件继续膨胀 */
export * from './analytics'
