using Blog.Application.Common;
using Blog.Application.Services.Collection;

namespace Blog.Application.Interfaces
{
    /// <summary>专栏的只读查询（投影到 DTO，避免把实体带进应用层）</summary>
    public interface ICollectionQueryRepository
    {
        /// <summary>
        /// 专栏列表。
        /// <paramref name="includeUnpublished"/> 为 false 时只返回 IsPublished 的专栏（前台）；
        /// true 时返回全部（管理端）。PostCount 只统计**已发布**文章。
        /// </summary>
        Task<List<CollectionDto>> GetAllAsync(bool includeUnpublished, CancellationToken cancellationToken = default);

        /// <summary>
        /// 专栏列表分页（只含已发布专栏，按 SortOrder、CreatedAt、Id 稳定排序）。
        /// PostCount 只统计未软删且已发布文章。调用方需传入归一化后的 page/pageSize。
        /// </summary>
        Task<PagedResult<CollectionDto>> GetPagedAsync(int page, int pageSize, CancellationToken cancellationToken = default);

        /// <summary>按 slug 取详情（含专栏内已发布文章，按专栏内 SortOrder）</summary>
        Task<CollectionDetailDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);

        /// <summary>
        /// 按 slug 取详情分页（元数据 + 专栏内已发布文章分页，按专栏内 SortOrder、PostId 稳定排序）。
        /// slug 规范化（trim + lower）与 <see cref="GetBySlugAsync"/> 一致；调用方需传入归一化后的 page/pageSize。
        /// </summary>
        Task<CollectionDetailPagedDto?> GetBySlugPagedAsync(string slug, int page, int pageSize, CancellationToken cancellationToken = default);

        /// <summary>按 id 取详情（管理端用，含未发布文章）</summary>
        Task<CollectionDetailDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    }
}
