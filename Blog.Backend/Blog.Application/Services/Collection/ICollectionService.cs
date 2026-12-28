using Blog.Application.Common;

namespace Blog.Application.Services.Collection
{
    /// <summary>
    /// 专栏：把多篇文章组织成一个系列。
    ///
    /// 与分类的区别：分类是「广度」上的单值归类（一篇文章一个分类），
    /// 专栏是「深度」上的系列组织，且**一篇文章可属于多个专栏**（多对多）。
    /// </summary>
    public interface ICollectionService
    {
        /// <summary>专栏列表。includeUnpublished=false 时只返回已发布（前台用）</summary>
        Task<List<CollectionDto>> GetAllAsync(bool includeUnpublished = false, CancellationToken cancellationToken = default);

        /// <summary>
        /// 专栏列表分页（公开只读）：只返回已发布专栏。
        /// page/pageSize 由服务层归一化（page &lt; 1 取 1；pageSize 缺省 12、上限 50）。
        /// </summary>
        Task<PagedResult<CollectionDto>> GetPagedAsync(int page, int pageSize, CancellationToken cancellationToken = default);

        /// <summary>按 slug 取专栏详情（含其文章列表）</summary>
        Task<CollectionDetailDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);

        /// <summary>
        /// 按 slug 取专栏详情分页（元数据 + 已发布文章分页）。
        /// 未发布专栏是否对外可见由控制层按当前用户判断（与 <see cref="GetBySlugAsync"/> 一致）。
        /// </summary>
        Task<CollectionDetailPagedDto?> GetBySlugPagedAsync(string slug, int page, int pageSize, CancellationToken cancellationToken = default);

        /// <summary>按 id 取专栏详情（管理端用，含未发布文章）</summary>
        Task<CollectionDetailDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

        Task<CollectionDto> CreateAsync(CreateCollectionRequest request, CancellationToken cancellationToken = default);

        Task<CollectionDto> UpdateAsync(Guid id, UpdateCollectionRequest request, CancellationToken cancellationToken = default);

        Task DeleteAsync(Guid id, int version, CancellationToken cancellationToken = default);

        /// <summary>整体设置专栏内的文章与顺序（多对多关系的权威入口）</summary>
        Task<CollectionDetailDto> SetPostsAsync(Guid id, SetCollectionPostsRequest request, CancellationToken cancellationToken = default);
    }
}
