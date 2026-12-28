using Blog.Application.Common;
using Blog.Application.Interfaces;
using Blog.Application.Services.Collection;
using Microsoft.EntityFrameworkCore;

namespace Blog.Infrastructure.Persistence.Repositories
{
    /// <summary>专栏只读查询：直接投影为 DTO</summary>
    public class CollectionQueryRepository : ICollectionQueryRepository
    {
        private readonly BlogDbContext _context;

        public CollectionQueryRepository(BlogDbContext context)
        {
            _context = context;
        }

        public async Task<List<CollectionDto>> GetAllAsync(bool includeUnpublished, CancellationToken cancellationToken = default)
        {
            var source = _context.Collections.AsNoTracking().Where(c => !c.IsDeleted);
            if (!includeUnpublished)
                source = source.Where(c => c.IsPublished);

            return await source
                .OrderBy(c => c.SortOrder)
                .ThenBy(c => c.CreatedAt)
                .Select(c => new CollectionDto(
                    c.Id,
                    c.Title,
                    c.Slug,
                    c.Description,
                    c.CoverImage,
                    c.SortOrder,
                    c.IsPublished,
                    // 只统计已发布文章（未发布的不该出现在前台的计数里）
                    c.PostLinks.Count(l => !l.Post!.IsDeleted && l.Post.PublishedAt != null),
                    c.Version))
                .ToListAsync(cancellationToken);
        }

        public async Task<PagedResult<CollectionDto>> GetPagedAsync(int page, int pageSize, CancellationToken cancellationToken = default)
        {
            // 公开接口：只返回已发布且未删除的专栏（与 GetAllAsync(false) 一致）
            var source = _context.Collections.AsNoTracking().Where(c => !c.IsDeleted && c.IsPublished);

            var total = await source.CountAsync(cancellationToken);

            // 用 long 计算偏移，避免超大 page 造成 int 溢出异常（越界页直接返回空 Items）
            var offset = (long)(page - 1) * pageSize;
            if (offset >= total)
                return PagedResult<CollectionDto>.Create([], page, pageSize, total);

            var items = await source
                .OrderBy(c => c.SortOrder)
                .ThenBy(c => c.CreatedAt)
                // 稳定排序：SortOrder 与 CreatedAt 都相同时按 Id 兜底，保证跨页不重不漏
                .ThenBy(c => c.Id)
                .Skip((int)offset)
                .Take(pageSize)
                .Select(c => new CollectionDto(
                    c.Id,
                    c.Title,
                    c.Slug,
                    c.Description,
                    c.CoverImage,
                    c.SortOrder,
                    c.IsPublished,
                    // 与 GetAllAsync 口径一致：只统计未软删且已发布文章
                    c.PostLinks.Count(l => !l.Post!.IsDeleted && l.Post.PublishedAt != null),
                    c.Version))
                .ToListAsync(cancellationToken);

            return PagedResult<CollectionDto>.Create(items, page, pageSize, total);
        }

        public async Task<CollectionDetailDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
        {
            var normalized = slug.Trim().ToLowerInvariant();
            var id = await _context.Collections
                .AsNoTracking()
                .Where(c => !c.IsDeleted && c.Slug == normalized)
                .Select(c => (Guid?)c.Id)
                .FirstOrDefaultAsync(cancellationToken);

            return id is null ? null : await GetByIdAsync(id.Value, cancellationToken);
        }

        public async Task<CollectionDetailPagedDto?> GetBySlugPagedAsync(string slug, int page, int pageSize, CancellationToken cancellationToken = default)
        {
            // slug 规范化与 GetBySlugAsync 一致：trim + lower
            var normalized = slug.Trim().ToLowerInvariant();

            // 元数据 + 已发布文章总数：PostCount 口径与列表/现有详情一致
            var collection = await _context.Collections
                .AsNoTracking()
                .Where(c => !c.IsDeleted && c.Slug == normalized)
                .Select(c => new CollectionDto(
                    c.Id,
                    c.Title,
                    c.Slug,
                    c.Description,
                    c.CoverImage,
                    c.SortOrder,
                    c.IsPublished,
                    c.PostLinks.Count(l => !l.Post!.IsDeleted && l.Post.PublishedAt != null),
                    c.Version))
                .FirstOrDefaultAsync(cancellationToken);

            if (collection is null) return null;

            var total = collection.PostCount;
            var offset = (long)(page - 1) * pageSize;

            // 页码越界（含超大 page）返回空 Items，但仍需带出正确的 Total / TotalPages
            IReadOnlyList<CollectionPostItemDto> items = [];
            if (offset < total)
            {
                items = await _context.PostCollections
                    .AsNoTracking()
                    .Where(l => l.CollectionId == collection.Id
                                && !l.Post!.IsDeleted
                                && l.Post.PublishedAt != null)
                    .OrderBy(l => l.SortOrder)
                    // 稳定排序：专栏内 SortOrder 相同时按 PostId 兜底，保证跨页不重不漏
                    .ThenBy(l => l.PostId)
                    .Skip((int)offset)
                    .Take(pageSize)
                    .Select(l => new CollectionPostItemDto(
                        l.PostId,
                        l.Post!.Title,
                        l.Post.Slug,
                        l.Post.Summary,
                        l.Post.CoverImage,
                        l.Post.PublishedAt,
                        l.Post.ViewCount,
                        l.SortOrder))
                    .ToListAsync(cancellationToken);
            }

            return new CollectionDetailPagedDto(
                collection,
                PagedResult<CollectionPostItemDto>.Create(items, page, pageSize, total));
        }

        public async Task<CollectionDetailDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        {
            return await _context.Collections
                .AsNoTracking()
                .Where(c => c.Id == id)
                .Select(c => new CollectionDetailDto(
                    c.Id,
                    c.Title,
                    c.Slug,
                    c.Description,
                    c.CoverImage,
                    c.SortOrder,
                    c.IsPublished,
                    c.PostLinks.Count(l => !l.Post!.IsDeleted && l.Post.PublishedAt != null),
                    c.Version,
                    c.PostLinks
                        .Where(l => !l.Post!.IsDeleted && l.Post.PublishedAt != null)
                        .OrderBy(l => l.SortOrder)
                        .Select(l => new CollectionPostItemDto(
                            l.PostId,
                            l.Post!.Title,
                            l.Post.Slug,
                            l.Post.Summary,
                            l.Post.CoverImage,
                            l.Post.PublishedAt,
                            l.Post.ViewCount,
                            l.SortOrder))
                        .ToList()))
                .FirstOrDefaultAsync(cancellationToken);
        }
    }
}
