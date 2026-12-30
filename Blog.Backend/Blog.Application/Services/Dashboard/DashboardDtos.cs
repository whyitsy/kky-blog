using Blog.Application.Services.Analytics;

namespace Blog.Application.Services.Dashboard
{
    // ------------------------------------------------------------------ 内容（现有数据对象）

    /// <summary>
    /// 内容存量 KPI。全部来自现有业务表（Posts/Categories/Tags/Collections/Authors/Users），
    /// 不包含新埋点阅读口径；<see cref="HistoricalViewTotal"/> 是 <c>Posts.ViewCount</c> 的旧口径累计。
    /// </summary>
    public sealed record ContentStockDto(
        int PublishedCount,
        int DraftCount,
        long TotalWordCount,
        int AverageWordCount,
        int SiteDays,
        int CategoryCount,
        int TagCount,
        int CollectionCount,
        int AuthorCount,
        int UserCount,
        int ActiveUserCount,
        int AdminUserCount,
        int AuthorUserCount,
        long HistoricalViewTotal,
        int PublishedInRange);

    /// <summary>近 24 个月发布节奏（站点时区的自然月；空月为 0）</summary>
    public sealed record MonthlyPublishingDto(string Month, int PublishedCount);

    /// <summary>分类/标签分布（只统计已发布文章）</summary>
    public sealed record ContentTaxonomyDto(Guid Id, string Name, string Slug, int PublishedPostCount);

    /// <summary>
    /// 专栏分布。现有模型只有「公开/隐藏」（<c>IsPublished</c>）与排序，没有「完更」字段，
    /// 因此这里不伪造完更状态，只返回公开状态与文章数。
    /// </summary>
    public sealed record ContentCollectionDto(
        Guid Id,
        string Title,
        string Slug,
        bool IsPublished,
        int SortOrder,
        int PublishedPostCount,
        int DraftPostCount,
        DateTimeOffset? LastPostAt);

    /// <summary>
    /// 作者贡献（按署名 Author 统计；作者与登录账号是两个对象）。
    /// <see cref="TotalWordCount"/> 与内容存量口径一致：只统计**已发布**文章字数（草稿字数不计入）。
    /// </summary>
    public sealed record ContentAuthorDto(
        Guid Id,
        string Name,
        int PublishedCount,
        int DraftCount,
        long TotalWordCount,
        DateTimeOffset? LastPublishedAt);

    /// <summary>Top 文章（按历史累计浏览旧口径排序，标题/分类/标签取当前值）</summary>
    public sealed record ContentTopPostDto(
        Guid Id,
        string Title,
        string Slug,
        string? CategoryName,
        IReadOnlyList<string> Tags,
        int HistoricalViewCount,
        int WordCount,
        DateTimeOffset? PublishedAt);

    /// <summary>零浏览/列表用的精简文章信息（旧口径 ViewCount）</summary>
    public sealed record ContentPostListItemDto(
        Guid Id,
        string Title,
        string Slug,
        string? CategoryName,
        int HistoricalViewCount,
        int WordCount,
        DateTimeOffset? PublishedAt);

    /// <summary>陈旧内容：已发布且 (UpdatedAt ?? PublishedAt) 早于阈值</summary>
    public sealed record ContentStalePostDto(
        Guid Id,
        string Title,
        string Slug,
        string? CategoryName,
        DateTimeOffset? PublishedAt,
        DateTimeOffset? UpdatedAt,
        DateTimeOffset LastActivityAt,
        int DaysSinceUpdate,
        int HistoricalViewCount);

    /// <summary>草稿年龄（按 (UpdatedAt ?? CreatedAt) 与站点时区自然日计算）</summary>
    public sealed record ContentDraftItemDto(
        Guid Id,
        string Title,
        string Slug,
        DateTimeOffset CreatedAt,
        DateTimeOffset? UpdatedAt,
        DateTimeOffset LastActivityAt,
        int AgeDays,
        int WordCount);

    /// <summary>未被任何已发布文章使用的标签</summary>
    public sealed record ContentUnusedTagDto(Guid Id, string Name, string Slug);

    /// <summary>内容页签聚合结果（库存 + 发布节奏 + 分布 + Top/异常内容）</summary>
    public sealed record DashboardContentDto(
        AnalyticsRangeDto Range,
        string Timezone,
        DateTimeOffset GeneratedAt,
        ContentStockDto Stock,
        IReadOnlyList<MonthlyPublishingDto> MonthlyPublishing,
        IReadOnlyList<ContentTaxonomyDto> Categories,
        IReadOnlyList<ContentTaxonomyDto> Tags,
        IReadOnlyList<ContentCollectionDto> Collections,
        IReadOnlyList<ContentAuthorDto> Authors,
        IReadOnlyList<ContentTopPostDto> TopPosts,
        int ZeroViewCount,
        IReadOnlyList<ContentPostListItemDto> ZeroViewPosts,
        int StaleCount,
        int StaleMonths,
        IReadOnlyList<ContentStalePostDto> StalePosts,
        IReadOnlyList<ContentDraftItemDto> Drafts,
        IReadOnlyList<ContentUnusedTagDto> UnusedTags,
        int ListLimit,
        string HistoricalViewsNote);

    // ------------------------------------------------------------------ 站内 SEO（无 GSC）

    public sealed record SeoIssuePostDto(Guid Id, string Title, string Slug, DateTimeOffset? PublishedAt);

    public sealed record SeoSlugIssueDto(Guid Id, string Name, string Slug);

    /// <summary>
    /// 已发布文章的占位 slug 统计（列表最多 <c>ListLimit</c> 条，计数为全量）。
    ///
    /// <para>「占位 slug」指仍为迁移/自动生成形态（<c>post-{Id前12位hex}</c>，可带 <c>-2</c> 等唯一化后缀）
    /// 的 slug，判定与 <see cref="Common.SlugRules.IsFallback"/> 等价。文章标题/描述/分享图不再提供文章级 SEO 字段，
    /// 标题使用文章标题、描述使用摘要/正文、分享图使用封面/站点默认图。</para>
    /// </summary>
    public sealed record SeoPostAuditDto(
        int PublishedCount,
        int FallbackSlugCount,
        IReadOnlyList<SeoIssuePostDto> FallbackSlug);

    /// <summary>
    /// 分类/标签的占位 slug 统计（<c>category-...</c>/<c>tag-...</c> fallback 形态）与专栏的 slug 缺失检查。
    /// 专栏没有自动 fallback；分类/标签/专栏的 slug 都是数据库 NOT NULL，因此专栏「缺失」正常应为 0。
    /// </summary>
    public sealed record SeoSlugAuditDto(
        int CategoryCount,
        int CategoriesFallbackSlug,
        IReadOnlyList<SeoSlugIssueDto> CategoriesFallbackSlugList,
        int TagCount,
        int TagsFallbackSlug,
        IReadOnlyList<SeoSlugIssueDto> TagsFallbackSlugList,
        int CollectionCount,
        int CollectionsMissingSlug,
        IReadOnlyList<SeoSlugIssueDto> CollectionsMissingSlugList);

    /// <summary>站点级 SEO 配置是否已填写（只返回布尔值，不回显验证码）</summary>
    public sealed record SeoSiteSettingsDto(
        string SiteName,
        bool SiteDescriptionConfigured,
        bool DefaultOgImageConfigured,
        bool VerificationGoogleConfigured,
        bool VerificationBingConfigured,
        bool VerificationBaiduConfigured);

    /// <summary>sitemap 统计（与公开 /sitemap.xml 的公开规则一致，仅站内数据）</summary>
    public sealed record SitemapStatusDto(
        int UrlCount,
        int StaticPageCount,
        int CollectionUrlCount,
        int CategoryUrlCount,
        int TagUrlCount,
        int PostUrlCount,
        DateTimeOffset? LastModified);

    /// <summary>公开 SEO 端点链接（规范域名未配置时退化为站内绝对路径）</summary>
    public sealed record SeoLinksDto(string? SiteBaseUrl, string Sitemap, string Robots, string Rss);

    /// <summary>SSR 失败/重定向记录（301/404/410；不含 query/IP/UA）</summary>
    public sealed record SeoRouteEventDto(
        long Id,
        DateTimeOffset OccurredAt,
        string Path,
        int Status,
        string? RedirectTo,
        string Source,
        bool? IsBot);

    public sealed record SeoRouteEventsDto(
        int TotalEvents,
        int Redirect301Count,
        int NotFound404Count,
        int Gone410Count,
        IReadOnlyList<SeoRouteEventDto> RecentEvents,
        int RetentionDays);

    /// <summary>
    /// SEO 页签：只展示站内 SEO 字段完整度 + 站点配置 + sitemap/robots/rss 状态。
    /// 按裁定 B14 不接入 Search Console/Bing/百度自动数据，无外部流量/排名指标。
    /// </summary>
    public sealed record DashboardSeoDto(
        DateTimeOffset GeneratedAt,
        SeoLinksDto Links,
        SeoSiteSettingsDto Site,
        SeoPostAuditDto Posts,
        SeoSlugAuditDto Taxonomies,
        SitemapStatusDto Sitemap,
        SeoRouteEventsDto SeoRouteEvents,
        int ListLimit);

    // ------------------------------------------------------------------ 运维与安全（Phase 3 已接入）

    /// <summary>采集管道健康（只统计匿名事件表，不包含 HTTP 状态码/登录失败）</summary>
    public sealed record PipelineHealthDto(
        long TotalEventCount,
        DateTimeOffset? EarliestEventAt,
        DateTimeOffset? LatestEventAt,
        int EventsInRange,
        AnalyticsBotStatsDto Bots,
        int RetentionDays,
        string? DataSince,
        bool HasData);

    public sealed record OpsAccountsDto(
        int Total,
        int Active,
        int Disabled,
        int Admins,
        int Authors,
        DateTimeOffset? LatestLoginAt);

    public sealed record OpsExternalLoginDto(string Provider, int BindingCount, DateTimeOffset? LastLoginAt);

    public sealed record OpsAuthorLinksDto(int AuthorCount, int LinkedAuthorCount, int AuthorsWithoutAccount);

    /// <summary>Phase 3 数据源接入状态（全部已接入）</summary>
    public sealed record OpsSourcesDto(
        bool RequestMetrics,
        bool SecurityEvents,
        bool SeoRouteEvents,
        bool AuditLogs,
        string Phase);

    public sealed record OpsRequestTrendDto(
        string Date,
        int Requests,
        int ClientErrors,
        int ServerErrors,
        int RateLimited);

    public sealed record OpsRequestRouteDto(
        string Source,
        string Route,
        string Method,
        int Requests,
        int ClientErrors,
        int ServerErrors,
        int RateLimited,
        double AverageDurationMs,
        int MaxDurationMs);

    /// <summary>请求指标（WebApi 中间件 + SSR 上报；按小时桶聚合，4xx 不含 429）</summary>
    public sealed record OpsRequestMetricsDto(
        int TotalRequests,
        int ClientErrors,
        int ServerErrors,
        int RateLimited,
        double AverageDurationMs,
        int MaxDurationMs,
        IReadOnlyList<OpsRequestTrendDto> Trend,
        IReadOnlyList<OpsRequestRouteDto> TopRoutes,
        IReadOnlyList<OpsRequestRouteDto> SlowRoutes,
        int RetentionDays);

    public sealed record OpsSecurityEventDto(
        long Id,
        DateTimeOffset OccurredAt,
        string EventType,
        Guid? AccountId,
        string? IpAddress,
        string? Detail);

    public sealed record OpsSecurityIpDto(
        string IpAddress,
        int EventCount,
        DateTimeOffset LastSeenAt,
        string? LastEventType);

    /// <summary>安全事件（登录失败 / 限流）：AdminOnly、不缓存；完整 IP 仅在保留期内可见。</summary>
    public sealed record OpsSecurityEventsDto(
        int TotalEvents,
        int LoginFailedCount,
        int RateLimitedCount,
        IReadOnlyList<OpsSecurityIpDto> TopIps,
        IReadOnlyList<OpsSecurityEventDto> RecentEvents,
        int RetentionDays);

    public sealed record OpsAuditLogDto(
        long Id,
        DateTimeOffset OccurredAt,
        Guid? ActorUserId,
        string? ActorEmail,
        string Action,
        string TargetType,
        string? TargetId,
        string Summary);

    public sealed record OpsAuditLogsDto(
        int TotalEvents,
        IReadOnlyList<OpsAuditLogDto> RecentEvents,
        int RetentionDays);


    public sealed record DashboardOpsDto(
        AnalyticsRangeDto Range,
        string Timezone,
        DateTimeOffset GeneratedAt,
        string? DataSince,
        bool HasData,
        PipelineHealthDto Pipeline,
        OpsAccountsDto Accounts,
        IReadOnlyList<OpsExternalLoginDto> ExternalLogins,
        OpsAuthorLinksDto AuthorLinks,
        OpsRequestMetricsDto RequestMetrics,
        OpsSecurityEventsDto SecurityEvents,
        SeoRouteEventsDto SeoRouteEvents,
        OpsAuditLogsDto AuditLogs,
        OpsSourcesDto Sources);
}
