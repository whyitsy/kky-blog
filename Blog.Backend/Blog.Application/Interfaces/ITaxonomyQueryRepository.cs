using Blog.Application.Services.Category;
using Blog.Application.Services.Seo;
using Blog.Application.Services.Tag;

namespace Blog.Application.Interfaces
{
    /// <summary>分类只读查询</summary>
    public interface ICategoryQueryRepository
    {
        Task<List<CategoryDto>> GetAllWithPostCountAsync(CancellationToken cancellationToken = default);

        /// <summary>按 slug 取分类（含已发布文章数）</summary>
        Task<CategoryDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);

        /// <summary>sitemap 用的分类条目（仅已发布文章数 &gt; 0 的分类）</summary>
        Task<List<SeoSlugEntryDto>> GetForSeoAsync(CancellationToken cancellationToken = default);

        Task<List<SlugBackfillCandidate>> GetSlugBackfillCandidatesAsync(CancellationToken cancellationToken = default);
    }

    /// <summary>标签只读查询</summary>
    public interface ITagQueryRepository
    {
        Task<List<TagDto>> GetAllWithPostCountAsync(CancellationToken cancellationToken = default);

        /// <summary>按 slug 取标签（含已发布文章数）</summary>
        Task<TagDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);

        /// <summary>sitemap 用的标签条目（仅已发布文章数 &gt; 0 的标签）</summary>
        Task<List<SeoSlugEntryDto>> GetForSeoAsync(CancellationToken cancellationToken = default);

        Task<List<SlugBackfillCandidate>> GetSlugBackfillCandidatesAsync(CancellationToken cancellationToken = default);
    }
}
