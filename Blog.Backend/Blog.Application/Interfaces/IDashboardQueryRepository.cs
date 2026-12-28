using Blog.Application.Services.Dashboard;

namespace Blog.Application.Interfaces
{
    /// <summary>
    /// 内容存量/SEO/运维占位所需的跨表只读查询。
    /// 只返回投影行，时间分桶（站点时区月/日）、年龄天数与 DTO 组装在 Application 层完成；
    /// 全部查询走 EF 参数化，不拼接 SQL。
    /// </summary>
    /// <summary>
    /// 内容聚合查询参数：发布时间窗口 [WindowFromUtc, WindowToUtc) 用于发布节奏与区间发布数；
    /// StaleCutoffUtc 之前最后活动（UpdatedAt ?? PublishedAt）的已发布文章算陈旧。
    /// </summary>
    public sealed record DashboardContentQuery(
        DateTimeOffset WindowFromUtc,
        DateTimeOffset WindowToUtc,
        DateTimeOffset StaleCutoffUtc,
        int ListLimit,
        int TopN);

    public sealed record ContentStaleRow(
        Guid Id,
        string Title,
        string Slug,
        string? CategoryName,
        DateTimeOffset? PublishedAt,
        DateTimeOffset? UpdatedAt,
        DateTimeOffset LastActivityAt,
        int HistoricalViewCount);

    public sealed record ContentDraftRow(
        Guid Id,
        string Title,
        string Slug,
        DateTimeOffset CreatedAt,
        DateTimeOffset? UpdatedAt,
        DateTimeOffset LastActivityAt,
        int WordCount);

    public sealed record DashboardContentData(
        int PublishedCount,
        int DraftCount,
        long TotalWordCount,
        long HistoricalViewTotal,
        int CategoryCount,
        int TagCount,
        int CollectionCount,
        int AuthorCount,
        int UserCount,
        int ActiveUserCount,
        int AdminUserCount,
        int AuthorUserCount,
        IReadOnlyList<DateTimeOffset> PublishedAtInWindow,
        IReadOnlyList<ContentTaxonomyDto> Categories,
        IReadOnlyList<ContentTaxonomyDto> Tags,
        IReadOnlyList<ContentCollectionDto> Collections,
        IReadOnlyList<ContentAuthorDto> Authors,
        IReadOnlyList<ContentTopPostDto> TopPosts,
        int ZeroViewCount,
        IReadOnlyList<ContentPostListItemDto> ZeroViewPosts,
        int StaleCount,
        IReadOnlyList<ContentStaleRow> StalePosts,
        IReadOnlyList<ContentDraftRow> Drafts);

    public sealed record SeoPostAuditRow(Guid Id, string Title, string Slug, DateTimeOffset? PublishedAt);

    public sealed record SeoEntityRow(Guid Id, string Name, string Slug);

    /// <summary>已发布文章的 SEO 审计结果（数据库端聚合计数 + 截断列表，不把全量文章加载进内存）</summary>
    public sealed record SeoPostAuditData(
        int PublishedCount,
        int FallbackSlugCount,
        IReadOnlyList<SeoPostAuditRow> FallbackSlug,
        int MissingSeoTitleCount,
        IReadOnlyList<SeoPostAuditRow> MissingSeoTitle,
        int MissingMetaDescriptionCount,
        IReadOnlyList<SeoPostAuditRow> MissingMetaDescription,
        int MissingOgImageCount,
        IReadOnlyList<SeoPostAuditRow> MissingOgImage);

    /// <summary>分类/标签占位 slug 与专栏 slug 缺失检查结果</summary>
    public sealed record SeoSlugAuditData(
        int CategoryCount,
        int CategoriesFallbackSlug,
        IReadOnlyList<SeoEntityRow> CategoriesFallbackSlugList,
        int TagCount,
        int TagsFallbackSlug,
        IReadOnlyList<SeoEntityRow> TagsFallbackSlugList,
        int CollectionCount,
        int CollectionsMissingSlug,
        IReadOnlyList<SeoEntityRow> CollectionsMissingSlugList);

    public sealed record DashboardSeoData(
        SeoPostAuditData Posts,
        SeoSlugAuditData Taxonomies);

    public sealed record DashboardOpsData(
        long TotalEventCount,
        DateTimeOffset? EarliestEventAt,
        DateTimeOffset? LatestEventAt,
        int EventsInRange,
        int AccountTotal,
        int AccountActive,
        int AccountAdmins,
        int AccountAuthors,
        DateTimeOffset? LatestLoginAt,
        IReadOnlyList<OpsExternalLoginDto> ExternalLogins,
        int AuthorCount,
        int LinkedAuthorCount);

    public interface IDashboardQueryRepository
    {
        Task<DashboardContentData> GetContentAsync(
            DashboardContentQuery query, CancellationToken cancellationToken = default);

        Task<DashboardSeoData> GetSeoAsync(CancellationToken cancellationToken = default);

        Task<DashboardOpsData> GetOpsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default);
    }
}
