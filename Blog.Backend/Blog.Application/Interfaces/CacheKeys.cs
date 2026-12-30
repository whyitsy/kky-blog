using Blog.Application.Services.Post;
using Blog.Application.Services.Site;

namespace Blog.Application.Interfaces
{
    /// <summary>
    /// 缓存 key 规范：blog:{模块}:{操作}:v{版本}:{固定维度}:{可选hash}
    ///
    /// 约定：
    ///   - 固定前缀 blog:，便于前缀失效，也避免与其他应用共用 Redis 时冲突
    ///   - 模块 + 操作 定位业务语义（不单独再放「实体」段，避免 posts:post: 这类冗余）
    ///   - v{版本} 用于「缓存结构不兼容变更」时整体失效：改版本号即可，
    ///     旧 key 无人访问、靠 TTL 自然消失，无需 SCAN 清理
    ///   - 固定维度用短键名，缺省值用 - 占位，保持段数固定便于排查
    ///   - 不可枚举的长文本（如关键词）做 SHA256 取前 16 位
    /// </summary>
    public static class CacheKeys
    {
        private const string Prefix = "blog:";

        /// <summary>
        /// 缓存结构版本。DTO 结构发生不兼容变更时 +1。
        /// v2：PostCardDto/PostDetailDto 增加 slug 与 SEO 字段、SiteConfigDto 增加站点 SEO 字段。
        /// </summary>
        private const int Version = 2;

        public const string PostsPrefix = Prefix + "posts:";
        public const string SitePrefix = Prefix + "site:";
        public const string TaxonomyPrefix = Prefix + "taxonomy:";
        public const string StatsPrefix = Prefix + "stats:";
        public const string AuthPrefix = Prefix + "auth:";
        public const string SeoPrefix = Prefix + "seo:";
        public const string AnalyticsPrefix = Prefix + "analytics:";

        // ---------------------------------------------------------------- posts

        public static string PostList(PostQueryRequest query) =>
            $"{PostsPrefix}list:v{Version}" +
            $":p{query.Page}s{query.PageSize}" +
            $":c{Dash(query.CategoryId)}t{Dash(query.TagId)}" +
            $":col{Dash(query.CollectionId)}a{Dash(query.AuthorId)}o{Dash(query.OwnedByUserId)}" +
            $":k{Hash(query.Keyword)}" +
            $":u{(query.IncludeUnpublished ? 1 : 0)}" +
            // 发布状态维度：-（不筛）/1（已发布）/0（草稿）。
            // 新增该段后旧键（没有 :pub… 段）不会再被读到，旧缓存只会靠 TTL 自然消失；
            // 不需要为此提升 Version（Version 只管 DTO 结构不兼容变更）。
            $":pub{(query.Published.HasValue ? (query.Published.Value ? "1" : "0") : "-")}";

        public static string PostDetail(Guid id) => $"{PostsPrefix}detail:v{Version}:{id}";

        /// <summary>公开只读详情（按 slug）。与会计数的 Id 详情分键，避免浏览量语义混用</summary>
        public static string PostDetailBySlug(string slug) =>
            $"{PostsPrefix}detail-by-slug:v{Version}:{slug}";

        /// <summary>
        /// 归档列表。版本段与其它键同源（<c>v{Version}</c>），**不要写死 v1**：
        /// 写死的话，<see cref="Version"/> 提升时归档缓存不会跟着整体失效
        /// （旧 key 无人访问、靠 TTL 自然消失），而这一点在任何日志里都看不出来。
        ///
        /// <para>为什么是 <c>static readonly</c> 而不是 <c>const</c>：C# 的常量插值字符串
        /// 要求插值洞也是**字符串**常量，而 <see cref="Version"/> 是 int。
        /// 用 readonly 才能既保住 const 般的用法，又让版本号只有一个来源。</para>
        /// </summary>
        public static readonly string PostArchives = $"{PostsPrefix}archives:v{Version}:-";

        // ---------------------------------------------------------------- taxonomy

        public static string Categories => $"{TaxonomyPrefix}categories:v{Version}:-";

        public static string Tags => $"{TaxonomyPrefix}tags:v{Version}:-";

        /// <summary>前台：仅已发布专栏</summary>
        public static string Collections => $"{TaxonomyPrefix}collections:v{Version}:published";

        /// <summary>管理端：含未发布专栏</summary>
        public static string CollectionsAll => $"{TaxonomyPrefix}collections:v{Version}:all";

        // ---------------------------------------------------------------- site

        public static string SiteConfig => $"{SitePrefix}config:v{Version}:-";

        /// <summary>公开首屏：仅可见社交链接</summary>
        public static string SiteSocialLinks => $"{SitePrefix}social:v{Version}:visible";

        /// <summary>管理端配置页：含隐藏项，与公开缓存分离</summary>
        public static string SiteSocialLinksAll => $"{SitePrefix}social:v{Version}:all";

        public static string SiteStats => $"{StatsPrefix}summary:v{Version}:-";

        // ---------------------------------------------------------------- seo

        /// <summary>sitemap / RSS / robots 的缓存键包含规范域名：切换域名后不会读到旧链接</summary>
        public static string Sitemap(string baseUrl) => $"{SeoPrefix}sitemap:v{Version}:{Hash(baseUrl)}";

        public static string Rss(string baseUrl) => $"{SeoPrefix}rss:v{Version}:{Hash(baseUrl)}";

        public static string Robots(string baseUrl) => $"{SeoPrefix}robots:v{Version}:{Hash(baseUrl)}";

        // ---------------------------------------------------------------- auth

        /// <summary>账号信息缓存（TokenVersion 校验路径用）。key 为账号 id</summary>
        public static string UserById(Guid userId) => $"{AuthPrefix}user:v{Version}:{userId}";

        // ---------------------------------------------------------------- analytics

        /// <summary>后台总览聚合（键含区间、站点时区与结构版本；访问明细不缓存）</summary>
        public static string AnalyticsOverview(DateOnly from, DateOnly to, string timezone) =>
            $"{AnalyticsPrefix}overview:v{Version}:{Date(from)}:{Date(to)}:{timezone}";

        public static string AnalyticsTraffic(DateOnly from, DateOnly to, string timezone) =>
            $"{AnalyticsPrefix}traffic:v{Version}:{Date(from)}:{Date(to)}:{timezone}";

        public static string AnalyticsAudience(DateOnly from, DateOnly to, string timezone) =>
            $"{AnalyticsPrefix}audience:v{Version}:{Date(from)}:{Date(to)}:{timezone}";

        public static string AnalyticsSearch(DateOnly from, DateOnly to, string timezone) =>
            $"{AnalyticsPrefix}search:v{Version}:{Date(from)}:{Date(to)}:{timezone}";

        /// <summary>内容页签（现有数据对象）：键含区间、时区、陈旧阈值月数与结构版本</summary>
        public static string AnalyticsContent(DateOnly from, DateOnly to, string timezone, int staleMonths) =>
            $"{AnalyticsPrefix}content:v{Version}:{Date(from)}:{Date(to)}:{timezone}:s{staleMonths}";

        /// <summary>站内 SEO 状态：键含规范域名（切换域名后不会读到旧链接/旧 sitemap 统计）</summary>
        public static string AnalyticsSeo(string baseUrl) =>
            $"{AnalyticsPrefix}seo:v{Version}:{Hash(baseUrl)}";

        /// <summary>保留的历史 key 生成器；当前 ops 接口因安全事件含完整 IP 不缓存，不再使用该键。</summary>
        public static string AnalyticsOps(DateOnly from, DateOnly to, string timezone) =>
            $"{AnalyticsPrefix}ops:v{Version}:{Date(from)}:{Date(to)}:{timezone}";

        // ---------------------------------------------------------------- helpers

        /// <summary>缺省维度用 - 占位，保持 key 段数固定</summary>
        private static string Dash(Guid? value) => value?.ToString() ?? "-";

        /// <summary>日期用固定 yyyy-MM-dd 格式，避免不同区域设置产生不同 key</summary>
        private static string Date(DateOnly value) =>
            value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>关键词做摘要，避免超长或特殊字符污染 key</summary>
        private static string Hash(string? keyword)
        {
            if (string.IsNullOrWhiteSpace(keyword)) return "-";

            var bytes = System.Text.Encoding.UTF8.GetBytes(keyword.Trim());
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..16];
        }
    }
}
