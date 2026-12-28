namespace Blog.Application.Services.Seo
{
    /// <summary>sitemap/RSS 用的已发布文章条目（只含公开可索引字段，不含正文）</summary>
    public sealed record SeoPostEntryDto(
        Guid Id,
        string Title,
        string Slug,
        string Summary,
        DateTimeOffset? PublishedAt,
        DateTimeOffset? UpdatedAt);

    /// <summary>sitemap 用的分类/标签条目（只含 slug；空分类/标签由查询过滤）</summary>
    public sealed record SeoSlugEntryDto(string Slug);

    /// <summary>后台 slug 回填候选（非软删；Title 对分类/标签而言就是名称）</summary>
    public sealed record SlugBackfillCandidate(Guid Id, string Slug, string Title);

    /// <summary>
    /// 后台回填结果统计。Remaining* 是该类型处理完本次 limit 后**剩余**的 fallback 形态条数，
    /// 便于管理员判断是否还需要再次调用。
    /// </summary>
    public sealed record SlugBackfillResultDto(
        int PostsUpdated,
        int CategoriesUpdated,
        int TagsUpdated,
        int TotalUpdated,
        int PostsRemaining,
        int CategoriesRemaining,
        int TagsRemaining,
        int TotalRemaining,
        int Limit);
}
