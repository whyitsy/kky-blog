namespace Blog.Application.Services.Post
{
    /// <summary>标签简要信息（含 slug，供前端直接拼 /tags/{slug}）</summary>
    public record TagBriefDto(Guid Id, string Name, string Slug);

    /// <summary>文章列表卡片数据（首页 / 标签 / 分类 / 搜索结果共用）</summary>
    public record PostCardDto(
        Guid Id,
        string Title,
        string Slug,
        string Summary,
        string CoverImage,
        Guid? CategoryId,
        string? CategoryName,
        string? CategorySlug,
        List<TagBriefDto> Tags,
        List<CollectionBriefDto> Collections,
        DateTimeOffset? PublishedAt,
        int ViewCount
    );

    /// <summary>文章详情（Version 为乐观锁版本号，写操作需回传）</summary>
    public record PostDetailDto(
        Guid Id,
        string Title,
        string Slug,
        string Content,
        string Summary,
        string CoverImage,
        string? SeoTitle,
        string? MetaDescription,
        string? OgImage,
        Guid? CategoryId,
        string? CategoryName,
        string? CategorySlug,
        List<TagBriefDto> Tags,
        List<CollectionBriefDto> Collections,
        Guid AuthorId,
        string? AuthorName,
        string? AuthorAvatar,
        Guid? CreatedByUserId,
        DateTimeOffset? PublishedAt,
        DateTimeOffset? UpdatedAt,
        int ViewCount,
        int WordCount,
        int Version
    );

    /// <summary>专栏简要信息（用于文章详情/列表展示归属）</summary>
    public record CollectionBriefDto(Guid Id, string Title, string Slug);

    /// <summary>
    /// 创建文章。
    /// Summary：留空则自动取正文前 50 字，填写则以填写内容为准。
    /// CollectionIds：所属专栏（一篇文章可属于多个专栏），可选。
    /// AuthorId：署名作者，仅管理员可指定；作者身份登录时忽略（强制为自己）。
    /// Slug：可选。留空时由 DeepSeek 生成，失败/未配置时回退 post-{Id前12位hex}；
    /// 显式传入时校验格式（非法 4001）与唯一性（冲突 4003）。
    /// SeoTitle / MetaDescription / OgImage：可选；OgImage 只允许本站媒体地址。
    /// </summary>
    public record CreatePostRequest(
        string Title,
        string Content,
        string? Summary,
        string? CoverImage,
        Guid? CategoryId,
        List<Guid>? TagIds,
        List<Guid>? CollectionIds,
        Guid? AuthorId,
        bool Publish = true,
        string? Slug = null,
        string? SeoTitle = null,
        string? MetaDescription = null,
        string? OgImage = null
    );

    /// <summary>
    /// 更新文章：Version 为乐观锁版本号，并发冲突时返回 409。
    /// 可选 SEO 字段语义（为避免旧管理端调用把已有 SEO 清空）：
    ///   - Slug 为 null/空白：保留原 slug（不会被自动改写）；
    ///   - SeoTitle / MetaDescription / OgImage 为 null：保留原值；传空字符串：清空。
    /// </summary>
    public record UpdatePostRequest(
        string Title,
        string Content,
        string? Summary,
        string? CoverImage,
        Guid? CategoryId,
        List<Guid>? TagIds,
        List<Guid>? CollectionIds,
        int Version,
        string? Slug = null,
        string? SeoTitle = null,
        string? MetaDescription = null,
        string? OgImage = null
    );

    public record ArchiveItemDto(Guid Id, string Title, string Slug, DateTimeOffset PublishedAt);

    public record ArchiveGroupDto(int Year, int Month, List<ArchiveItemDto> Items);

    /// <summary>
    /// 归档分页：一页包含若干个月份组（不是若干篇文章）。
    /// TotalPosts 为全部已发布文章数，TotalGroups 为全部月份组数。
    /// </summary>
    public record ArchivePageDto(
        int TotalPosts,
        int TotalGroups,
        int Page,
        int PageSize,
        bool HasMore,
        List<ArchiveGroupDto> Groups
    );

    /// <summary>文章列表查询参数</summary>
    public record PostQueryRequest
    {
        public int Page { get; init; } = 1;
        public int PageSize { get; init; } = 12;
        public Guid? CategoryId { get; init; }
        public Guid? TagId { get; init; }
        public Guid? CollectionId { get; init; }
        public Guid? AuthorId { get; init; }
        public string? Keyword { get; init; }

        /// <summary>true 时返回全部（含草稿），管理后台使用；默认 false（仅已发布）</summary>
        public bool IncludeUnpublished { get; init; } = false;

        /// <summary>
        /// 按发布状态筛选：true 只看已发布，false 只看草稿，null（默认）不按状态筛选。
        ///
        /// <para><b>安全语义</b>：它只是在 <see cref="IncludeUnpublished"/> 已决定的可见范围
        /// <b>之内</b>再收窄，绝不会放宽范围。因此 <c>IncludeUnpublished=false</c> 时传
        /// <c>Published=false</c> 会得到空集（「只已发布」与「只草稿」同时成立），
        /// 匿名请求不会因此读到草稿。</para>
        /// </summary>
        public bool? Published { get; init; }

        /// <summary>
        /// 仅返回「我创建的」文章（作者工作区用）。
        /// 由服务层根据当前登录用户填充后强制过滤；为 null 表示不过滤。
        /// </summary>
        public Guid? OwnedByUserId { get; init; }
    }
}
