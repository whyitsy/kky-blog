/**
 * SEO / slug 相关的纯函数：规范 URL 生成、slug 校验、SEO 字段长度建议。
 *
 * 只放**不依赖 Vue / 路由实例**的纯逻辑，便于在 `node --test` 下直接测试。
 * 真正的 slug 生成与唯一性校验由后端负责（DeepSeek → 确定性 fallback），
 * 前端这里只做输入提示与提前拦截明显非法的值，不替用户做最终决定。
 */

/** 与后端 `SlugRules.MaxLength` / `FieldLimits.SlugMaxLength` 对齐 */
export const SLUG_MAX_LENGTH = 200
/** 与后端 `FieldLimits.PostSeoTitle` 对齐（`Posts.SeoTitle` varchar(200)） */
export const SEO_TITLE_MAX_LENGTH = 200
/** SEO 标题的软建议上限（超出只提示，不阻止保存，也不做截断） */
export const SEO_TITLE_RECOMMENDED_MAX = 60
/** 与后端 `FieldLimits.PostMetaDescription` 对齐（`Posts.MetaDescription` varchar(300)） */
export const META_DESCRIPTION_MAX_LENGTH = 300
/** Meta 描述的建议长度区间（中文语境；软提示，不截断） */
export const META_DESCRIPTION_RECOMMENDED_MIN = 80
export const META_DESCRIPTION_RECOMMENDED_MAX = 160
/** 与后端 `FieldLimits.SiteDescription` 对齐 */
export const SITE_DESCRIPTION_MAX_LENGTH = 300
/** 与后端 `FieldLimits.SiteVerificationCode` 对齐 */
export const SITE_VERIFICATION_MAX_LENGTH = 200
/** 与后端 `MediaPath.MaxLength` 对齐（所有站内媒体地址列的最小长度上限） */
export const MEDIA_PATH_MAX_LENGTH = 200
/** 与后端 `MediaPath.OwnedPrefix` 对齐 */
export const OWNED_MEDIA_PREFIX = '/api/files/'

const SLUG_PATTERN = /^[a-z0-9]+(?:-[a-z0-9]+)*$/

/** 去首尾空白并转小写（与后端 `SlugRules.Normalize` 同构） */
export function normalizeSlug(value: string): string {
  return value.trim().toLowerCase()
}

/** 是否为合法 slug（先 normalize 再校验；空串不合法） */
export function isValidSlug(value: string): boolean {
  const normalized = normalizeSlug(value)
  return (
    normalized.length > 0 &&
    normalized.length <= SLUG_MAX_LENGTH &&
    SLUG_PATTERN.test(normalized)
  )
}

/**
 * slug 输入框的提示：留空返回 `''`（新建由后端生成 / 编辑保留原值），
 * 非法返回可读原因。与后端 `SlugRules.ValidateExplicit` 的规则保持一致。
 */
export function slugInputError(value: string): string {
  const normalized = normalizeSlug(value)
  if (normalized.length === 0) return ''
  if (normalized.length > SLUG_MAX_LENGTH) return `slug 长度不能超过 ${SLUG_MAX_LENGTH}`
  if (!SLUG_PATTERN.test(normalized)) return 'slug 只能包含小写字母、数字与中划线（如 my-post）'
  return ''
}

/** 文章规范路径 `/post/{slug}` */
export function postPath(slug: string): string {
  return `/post/${encodeURIComponent(slug)}`
}

/** 分类规范路径 `/categories/{slug}` */
export function categoryPath(slug: string): string {
  return `/categories/${encodeURIComponent(slug)}`
}

/** 标签规范路径 `/tags/{slug}` */
export function tagPath(slug: string): string {
  return `/tags/${encodeURIComponent(slug)}`
}

/** 拼出带 query 的站内路径；值为 undefined / 空串时省略（不产生 `?page=` 这类空参数） */
export function buildPath(
  pathname: string,
  query: Record<string, string | number | undefined>,
): string {
  const params = new URLSearchParams()
  for (const [key, value] of Object.entries(query)) {
    if (value === undefined || value === '') continue
    params.set(key, String(value))
  }
  const qs = params.toString()
  return qs ? `${pathname}?${qs}` : pathname
}

/** 首页分页链接：第 1 页回到 `/`（与旧 goPage 去掉 page 参数的行为一致） */
export function homePagePath(page: number): string {
  return buildPath('/', { page: page > 1 ? page : undefined })
}

/** 文章列表 / 搜索结果分页链接：保留 `keyword`，分页用 `page` */
export function postListPath(options: { page?: number; keyword?: string } = {}): string {
  const keyword = options.keyword?.trim()
  const page = options.page ?? 1
  return buildPath('/posts', {
    keyword: keyword || undefined,
    page: page > 1 ? page : undefined,
  })
}

/** 分类 / 标签详情页分页链接（路径由调用方给出，query 只带 page） */
export function taxonomyPagePath(basePath: string, page: number): string {
  return buildPath(basePath, { page: page > 1 ? page : undefined })
}

/** 专栏列表页路径：第 1 页省略 `?page=`（`/collections` 或 `/collections?page=N`） */
export function collectionListPath(page = 1): string {
  return buildPath('/collections', { page: page > 1 ? page : undefined })
}

/** 专栏详情页路径：`/collections/{slug}`，第 1 页省略 `?page=`，带分页为 `?page=N` */
export function collectionDetailPath(slug: string, page = 1): string {
  return buildPath(`/collections/${encodeURIComponent(slug)}`, {
    page: page > 1 ? page : undefined,
  })
}

/**
 * 站内媒体地址白名单（与后端 `MediaPath.IsOwned` 同构）。
 * 空串合法 = 「未设置」；其余只接受 `/api/files/` 下的受限字符路径。
 * 真正的强校验仍在服务端，这里用于编辑时提前提示。
 */
export function isOwnedMediaPath(value: string): boolean {
  const trimmed = value.trim()
  if (trimmed.length === 0) return true
  if (trimmed.length > MEDIA_PATH_MAX_LENGTH) return false
  if (!trimmed.startsWith(OWNED_MEDIA_PREFIX)) return false

  const relative = trimmed.slice(OWNED_MEDIA_PREFIX.length)
  if (relative.length === 0) return false
  if (relative.startsWith('/') || relative.endsWith('/')) return false
  if (relative.includes('..') || relative.includes('//')) return false

  return [...relative].every((char) => /[A-Za-z0-9/._-]/.test(char))
}

export interface SeoLengthHint {
  /** 超出硬上限（后端会拒绝保存） */
  invalid: boolean
  /** 超出软建议（只提示，不阻止保存） */
  warning: boolean
  /** 展示给编辑者的说明文案 */
  text: string
}

/** SEO 标题长度提示（硬上限 200；软建议 ≤ 60） */
export function seoTitleHint(value: string): SeoLengthHint {
  const length = value.trim().length
  if (length === 0) {
    return { invalid: false, warning: false, text: '留空时回退为文章标题' }
  }
  if (length > SEO_TITLE_MAX_LENGTH) {
    return {
      invalid: true,
      warning: true,
      text: `SEO 标题长度不能超过 ${SEO_TITLE_MAX_LENGTH}`,
    }
  }
  if (length > SEO_TITLE_RECOMMENDED_MAX) {
    return {
      invalid: false,
      warning: true,
      text: `已填 ${length} / ${SEO_TITLE_MAX_LENGTH} · 建议不超过 ${SEO_TITLE_RECOMMENDED_MAX} 个字符，过长可能在搜索结果中被截断`,
    }
  }
  return {
    invalid: false,
    warning: false,
    text: `已填 ${length} / ${SEO_TITLE_MAX_LENGTH} · 建议不超过 ${SEO_TITLE_RECOMMENDED_MAX} 个字符`,
  }
}

/** Meta 描述长度提示（硬上限 300；软建议 80–160） */
export function metaDescriptionHint(value: string): SeoLengthHint {
  const length = value.trim().length
  if (length === 0) {
    return { invalid: false, warning: false, text: '留空时由摘要 / 正文自动回退' }
  }
  if (length > META_DESCRIPTION_MAX_LENGTH) {
    return {
      invalid: true,
      warning: true,
      text: `Meta 描述长度不能超过 ${META_DESCRIPTION_MAX_LENGTH}`,
    }
  }
  const range = `${META_DESCRIPTION_RECOMMENDED_MIN}–${META_DESCRIPTION_RECOMMENDED_MAX}`
  if (length < META_DESCRIPTION_RECOMMENDED_MIN) {
    return {
      invalid: false,
      warning: true,
      text: `已填 ${length} / ${META_DESCRIPTION_MAX_LENGTH} · 建议 ${range} 个字符（偏短）`,
    }
  }
  if (length > META_DESCRIPTION_RECOMMENDED_MAX) {
    return {
      invalid: false,
      warning: true,
      text: `已填 ${length} / ${META_DESCRIPTION_MAX_LENGTH} · 建议 ${range} 个字符（过长可能被截断）`,
    }
  }
  return {
    invalid: false,
    warning: false,
    text: `已填 ${length} / ${META_DESCRIPTION_MAX_LENGTH} · 建议 ${range} 个字符`,
  }
}

/** 站点描述长度提示（硬上限 300；软建议 80–160） */
export function siteDescriptionHint(value: string): SeoLengthHint {
  const length = value.trim().length
  if (length === 0) {
    return { invalid: false, warning: false, text: '未设置时首页与列表页使用站点名称 / 主题默认文案' }
  }
  if (length > SITE_DESCRIPTION_MAX_LENGTH) {
    return {
      invalid: true,
      warning: true,
      text: `站点描述长度不能超过 ${SITE_DESCRIPTION_MAX_LENGTH}`,
    }
  }
  const range = `${META_DESCRIPTION_RECOMMENDED_MIN}–${META_DESCRIPTION_RECOMMENDED_MAX}`
  if (
    length < META_DESCRIPTION_RECOMMENDED_MIN ||
    length > META_DESCRIPTION_RECOMMENDED_MAX
  ) {
    return {
      invalid: false,
      warning: true,
      text: `已填 ${length} / ${SITE_DESCRIPTION_MAX_LENGTH} · 建议 ${range} 个字符`,
    }
  }
  return {
    invalid: false,
    warning: false,
    text: `已填 ${length} / ${SITE_DESCRIPTION_MAX_LENGTH} · 建议 ${range} 个字符`,
  }
}
