using Blog.Application.Common;
using Blog.Application.Services.Post;
using Blog.Application.Services.Seo;

namespace Blog.Application.Interfaces
{
    /// <summary>
    /// 文章只读查询仓储（返回 DTO 投影，避免列表页加载全文内容）
    /// </summary>
    public interface IPostQueryRepository
    {
        Task<PagedResult<PostCardDto>> GetPagedAsync(PostQueryRequest query, CancellationToken cancellationToken = default);

        Task<PostDetailDto?> GetDetailAsync(Guid id, CancellationToken cancellationToken = default);

        /// <summary>按 slug 取**已发布**文章详情（公开只读，不计数；草稿/软删返回 null）</summary>
        Task<PostDetailDto?> GetDetailBySlugAsync(string slug, CancellationToken cancellationToken = default);

        /// <summary>归档时间轴：按年月倒序分组，每组内按发布时间倒序</summary>
        Task<List<ArchiveGroupDto>> GetArchivesAsync(CancellationToken cancellationToken = default);

        /// <summary>已发布文章（sitemap 全量 / RSS 最近 N 篇；只含公开字段）</summary>
        Task<List<SeoPostEntryDto>> GetPublishedForSeoAsync(int? take, CancellationToken cancellationToken = default);

        /// <summary>仍为 fallback 形态的 slug 回填候选（查询侧过滤软删；是否 fallback 由应用层按规则判断）</summary>
        Task<List<SlugBackfillCandidate>> GetSlugBackfillCandidatesAsync(CancellationToken cancellationToken = default);
    }
}
