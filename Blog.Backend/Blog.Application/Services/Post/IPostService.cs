using Blog.Application.Common;

namespace Blog.Application.Services.Post
{
    public interface IPostService
    {
        Task<PagedResult<PostCardDto>> GetPagedAsync(PostQueryRequest query, CancellationToken cancellationToken = default);

        /// <summary>详情（**计数**）：浏览量 +1。用于公开文章页</summary>
        Task<PostDetailDto?> GetDetailAsync(Guid id, CancellationToken cancellationToken = default);

        /// <summary>
        /// 详情（**不计数**）：管理端/编辑页取数据用。
        /// 避免「后台取 version 查看一次就 +1 浏览量」的数据污染。
        /// </summary>
        Task<PostDetailDto?> GetDetailReadonlyAsync(Guid id, CancellationToken cancellationToken = default);

        /// <summary>
        /// 按 slug 取详情（**公开只读、不计数**）：供 SSR/公开页使用，不增加 ViewCount。
        /// 只返回已发布且未删除的文章；草稿/不存在一律返回 null（对外 404，不暴露存在性）。
        /// </summary>
        Task<PostDetailDto?> GetDetailBySlugAsync(string slug, CancellationToken cancellationToken = default);

        Task<List<ArchiveGroupDto>> GetArchivesAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// 归档分页（按月份组分页）。page/pageSize 由服务层归一化
        /// （page &lt; 1 取 1；pageSize 缺省 6、有效范围 1~24）。
        /// </summary>
        Task<ArchivePageDto> GetArchivesPagedAsync(int page, int pageSize, CancellationToken cancellationToken = default);

        Task<PostDetailDto> CreateAsync(CreatePostRequest request, CancellationToken cancellationToken = default);

        Task<PostDetailDto> UpdateAsync(Guid id, UpdatePostRequest request, CancellationToken cancellationToken = default);

        Task DeleteAsync(Guid id, int version, CancellationToken cancellationToken = default);

        Task<PostDetailDto> PublishAsync(Guid id, int version, bool publish, CancellationToken cancellationToken = default);
    }
}
