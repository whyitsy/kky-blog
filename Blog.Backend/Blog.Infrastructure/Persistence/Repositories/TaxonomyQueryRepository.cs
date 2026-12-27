using Blog.Application.Common;
using Blog.Application.Interfaces;
using Blog.Application.Services.Category;
using Blog.Application.Services.Seo;
using Blog.Application.Services.Tag;
using Blog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Blog.Infrastructure.Persistence.Repositories
{
    /// <summary>分类/标签的只读查询（含已发布文章数统计）</summary>
    public class TaxonomyQueryRepository : ICategoryQueryRepository, ITagQueryRepository
    {
        private readonly BlogDbContext _context;

        public TaxonomyQueryRepository(BlogDbContext context)
        {
            _context = context;
        }

        async Task<List<CategoryDto>> ICategoryQueryRepository.GetAllWithPostCountAsync(CancellationToken cancellationToken)
        {
            return await _context.Categories
                .AsNoTracking()
                .OrderBy(c => c.Name)
                .Select(c => new CategoryDto(
                    c.Id,
                    c.Name,
                    c.Slug,
                    c.Posts.Count(p => p.PublishedAt != null),
                    c.Version))
                .ToListAsync(cancellationToken);
        }

        async Task<List<TagDto>> ITagQueryRepository.GetAllWithPostCountAsync(CancellationToken cancellationToken)
        {
            return await _context.Tags
                .AsNoTracking()
                .OrderBy(t => t.Name)
                .Select(t => new TagDto(
                    t.Id,
                    t.Name,
                    t.Slug,
                    t.Posts.Count(p => p.PublishedAt != null),
                    t.Version))
                .ToListAsync(cancellationToken);
        }

        async Task<CategoryDto?> ICategoryQueryRepository.GetBySlugAsync(string slug, CancellationToken cancellationToken)
        {
            return await _context.Categories
                .AsNoTracking()
                .Where(c => c.Slug == slug)
                .Select(c => new CategoryDto(
                    c.Id,
                    c.Name,
                    c.Slug,
                    c.Posts.Count(p => p.PublishedAt != null),
                    c.Version))
                .FirstOrDefaultAsync(cancellationToken);
        }

        async Task<TagDto?> ITagQueryRepository.GetBySlugAsync(string slug, CancellationToken cancellationToken)
        {
            return await _context.Tags
                .AsNoTracking()
                .Where(t => t.Slug == slug)
                .Select(t => new TagDto(
                    t.Id,
                    t.Name,
                    t.Slug,
                    t.Posts.Count(p => p.PublishedAt != null),
                    t.Version))
                .FirstOrDefaultAsync(cancellationToken);
        }

        async Task<List<SeoSlugEntryDto>> ICategoryQueryRepository.GetForSeoAsync(CancellationToken cancellationToken)
        {
            // 只收录有已发布文章的分类（空分类页不进入 sitemap）
            return await _context.Categories
                .AsNoTracking()
                .Where(c => c.Slug != "" && c.Posts.Any(p => p.PublishedAt != null))
                .OrderBy(c => c.Name)
                .Select(c => new SeoSlugEntryDto(c.Slug))
                .ToListAsync(cancellationToken);
        }

        async Task<List<SeoSlugEntryDto>> ITagQueryRepository.GetForSeoAsync(CancellationToken cancellationToken)
        {
            return await _context.Tags
                .AsNoTracking()
                .Where(t => t.Slug != "" && t.Posts.Any(p => p.PublishedAt != null))
                .OrderBy(t => t.Name)
                .Select(t => new SeoSlugEntryDto(t.Slug))
                .ToListAsync(cancellationToken);
        }

        async Task<List<SlugBackfillCandidate>> ICategoryQueryRepository.GetSlugBackfillCandidatesAsync(
            CancellationToken cancellationToken)
        {
            return await _context.Categories
                .AsNoTracking()
                .OrderBy(c => c.CreatedAt)
                .ThenBy(c => c.Id)
                .Select(c => new SlugBackfillCandidate(c.Id, c.Slug, c.Name))
                .ToListAsync(cancellationToken);
        }

        async Task<List<SlugBackfillCandidate>> ITagQueryRepository.GetSlugBackfillCandidatesAsync(
            CancellationToken cancellationToken)
        {
            return await _context.Tags
                .AsNoTracking()
                .OrderBy(t => t.CreatedAt)
                .ThenBy(t => t.Id)
                .Select(t => new SlugBackfillCandidate(t.Id, t.Slug, t.Name))
                .ToListAsync(cancellationToken);
        }
    }
}
