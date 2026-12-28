import type {
  CollectionDetailDto,
  CollectionDto,
  PagedResult,
  PostDetailDto,
  PostListItemDto,
  TagDto,
} from '@/types'

/** 可被主题接管的公开站页面 */
export type PageId =
  | 'home'
  | 'post-list'
  | 'post-detail'
  | 'archive'
  | 'taxonomy'
  | 'collection-list'
  | 'collection-detail'
  | 'not-found'

/** 主题页面组件的统一 Props 形态（各页面模型见下方定义） */
export interface ThemePageProps<TModel> {
  model: TModel
}

// ---------------------------------------------------------------- home

export interface HomePageModel {
  result: PagedResult<PostListItemDto> | null
  loading: boolean
  /** 第 N 页的规范链接（主题用 RouterLink 渲染，保证可抓取；?page=N） */
  pageLink: (page: number) => string
  /** 首页侧栏：热门标签（已按文章数降序，最多 10 个） */
  tags: TagDto[]
  /** 首页侧栏：精选专栏（已按 sortOrder 排序，最多 3 个） */
  collections: CollectionDto[]
}

// ---------------------------------------------------------------- post list

export interface PostListPageModel {
  result: PagedResult<PostListItemDto> | null
  loading: boolean
  /** 页面大标题（如「搜索『vue』」「分类：后端」） */
  title: string
  /** 标题下方说明，如「共 N 篇文章」 */
  subtitle: string
  /** 第 N 页的规范链接（保留搜索 keyword 等参数；?page=N） */
  pageLink: (page: number) => string
}

// ---------------------------------------------------------------- post detail

export interface TocItem {
  id: string
  text: string
  level: number
}

export interface PostDetailPageModel {
  post: PostDetailDto | null
  loading: boolean
  /** 文章不存在（业务 4040 / 裸 404） */
  notFound: boolean
  /** 服务端故障 / 网络异常 */
  loadFailed: boolean
  /** 已渲染并净化后的正文 HTML */
  renderedContent: string
  toc: TocItem[]
  activeHeading: string
  /** 0-100 */
  readProgress: number
  readMinutes: number
  /** 已格式化的发布日期，如 2026/10/28 */
  publishedLabel: string
  retry: () => void
  /** 返回上一页；直接打开详情页时回文章列表 */
  goBack: () => void
  scrollToHeading: (id: string) => void
}

// ---------------------------------------------------------------- archive

export interface ArchiveItemModel {
  id: string
  /** 规范 slug（点击埋点上报 targetSlug 快照用） */
  slug: string
  /** 文章规范路径 `/post/{slug}`（由数据控制器生成） */
  to: string
  title: string
  /** 月-日，如 10-28 */
  dateLabel: string
  publishedAt: string
}

export interface ArchiveMonthModel {
  month: number
  items: ArchiveItemModel[]
}

export interface ArchiveYearModel {
  year: number
  months: ArchiveMonthModel[]
}

export interface ArchivePageModel {
  /** 全部已发布文章数（不是已加载数量） */
  total: number
  loading: boolean
  years: ArchiveYearModel[]
  /** 正在加载更早的归档（客户端视口懒加载） */
  loadingMore: boolean
  /** 是否还有更早的归档未加载 */
  hasMore: boolean
  /** 懒加载失败文案；空串表示没有错误（失败后不自动重试，需手动重试） */
  loadError: string
  /** 加载更早的归档（由视口哨兵自动触发或手动重试触发） */
  loadMore: () => void
}

// ---------------------------------------------------------------- taxonomy（标签墙 / 分类墙）

export interface TaxonomyItemModel {
  id: string
  name: string
  count: number
  /** 分类/标签规范路径 `/categories/{slug}` 或 `/tags/{slug}`（由数据控制器生成） */
  to: string
}

export interface TaxonomyPageModel {
  kind: 'tag' | 'category'
  eyebrow: string
  title: string
  subtitle: string
  items: TaxonomyItemModel[]
  loading: boolean
}

// ---------------------------------------------------------------- collections

export interface CollectionListPageModel {
  collections: CollectionDto[]
  loading: boolean
  /** 已发布专栏总数（不是当前页数量） */
  total: number
  page: number
  totalPages: number
  /** 第 N 页的规范链接（/collections?page=N；第 1 页省略 page） */
  pageLink: (page: number) => string
}

export interface CollectionDetailPageModel {
  /** 适配后的专栏详情（posts 为当前页文章，仍兼容现有主题 UI） */
  detail: CollectionDetailDto | null
  loading: boolean
  notFound: boolean
  loadFailed: boolean
  retry: () => void
  /** 专栏内已发布文章总数（不是当前页文章数） */
  total: number
  page: number
  pageSize: number
  totalPages: number
  /** 第 N 页的规范链接（/collections/{slug}?page=N；第 1 页省略 page） */
  pageLink: (page: number) => string
}

// ---------------------------------------------------------------- 404

export interface NotFoundPageModel {
  attemptedPath: string
  goHome: () => void
  goBack: () => void
}

// ---------------------------------------------------------------- 类型映射

export interface PageModelMap {
  home: HomePageModel
  'post-list': PostListPageModel
  'post-detail': PostDetailPageModel
  archive: ArchivePageModel
  taxonomy: TaxonomyPageModel
  'collection-list': CollectionListPageModel
  'collection-detail': CollectionDetailPageModel
  'not-found': NotFoundPageModel
}
