using Blog.Application.Interfaces;
using Blog.Application.Services.Dashboard;
using Blog.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Blog.Infrastructure.Persistence.Repositories
{
    /// <summary>
    /// 后台数据看板的内容存量 / 站内 SEO / 运维占位跨表查询。
    ///
    /// <para>只读、无原生 SQL：所有过滤/排序由 EF 参数化完成，不存在拼接注入；
    /// 软删除由全局查询过滤器统一排除。数据量按个人博客量级设计（发布节奏只加载近 24 个月
    /// 已发布时间，其余列表由数据库聚合/截断）。</para>
    /// </summary>
    public class DashboardQueryRepository : IDashboardQueryRepository
    {
        private readonly BlogDbContext _context;

        public DashboardQueryRepository(BlogDbContext context)
        {
            _context = context;
        }

        // ------------------------------------------------------------------ content

        public async Task<DashboardContentData> GetContentAsync(
            DashboardContentQuery query, CancellationToken cancellationToken = default)
        {
            var posts = _context.Posts.AsNoTracking();
            var published = posts.Where(p => p.PublishedAt != null);

            var publishedCount = await published.CountAsync(cancellationToken);
            var draftCount = await posts.CountAsync(p => p.PublishedAt == null, cancellationToken);
            var totalWords = await published.SumAsync(p => (long)p.WordCount, cancellationToken);
            var historicalViews = await published.SumAsync(p => (long)p.ViewCount, cancellationToken);

            var categoryCount = await _context.Categories.CountAsync(cancellationToken);
            var tagCount = await _context.Tags.CountAsync(cancellationToken);
            var collectionCount = await _context.Collections.CountAsync(cancellationToken);
            var authorCount = await _context.Authors.CountAsync(cancellationToken);

            var users = _context.Users.AsNoTracking();
            var userCount = await users.CountAsync(cancellationToken);
            var activeUserCount = await users.CountAsync(u => u.IsActive, cancellationToken);
            var adminUserCount = await users.CountAsync(u => u.Role == UserRole.Admin, cancellationToken);
            var authorUserCount = await users.CountAsync(u => u.Role == UserRole.Author, cancellationToken);

            var publishedDates = await published
                .Where(p => p.PublishedAt >= query.WindowFromUtc && p.PublishedAt < query.WindowToUtc)
                .Select(p => p.PublishedAt!.Value)
                .ToListAsync(cancellationToken);

            var categories = await _context.Categories.AsNoTracking()
                .Select(c => new ContentTaxonomyDto(
                    c.Id,
                    c.Name,
                    c.Slug,
                    c.Posts.Count(p => !p.IsDeleted && p.PublishedAt != null)))
                .ToListAsync(cancellationToken);

            var tags = await _context.Tags.AsNoTracking()
                .Select(t => new ContentTaxonomyDto(
                    t.Id,
                    t.Name,
                    t.Slug,
                    t.Posts.Count(p => !p.IsDeleted && p.PublishedAt != null)))
                .ToListAsync(cancellationToken);

            var collections = await _context.Collections.AsNoTracking()
                .Select(c => new ContentCollectionDto(
                    c.Id,
                    c.Title,
                    c.Slug,
                    c.IsPublished,
                    c.SortOrder,
                    c.PostLinks.Count(l => l.Post != null && !l.Post.IsDeleted && l.Post.PublishedAt != null),
                    c.PostLinks.Count(l => l.Post != null && !l.Post.IsDeleted && l.Post.PublishedAt == null),
                    c.PostLinks
                        .Where(l => l.Post != null && !l.Post.IsDeleted)
                        .Select(l => (DateTimeOffset?)(l.Post!.UpdatedAt ?? l.Post.PublishedAt ?? l.Post.CreatedAt))
                        .Max()))
                .ToListAsync(cancellationToken);

            var authors = await _context.Authors.AsNoTracking()
                .Select(a => new ContentAuthorDto(
                    a.Id,
                    a.Name,
                    a.Posts.Count(p => !p.IsDeleted && p.PublishedAt != null),
                    a.Posts.Count(p => !p.IsDeleted && p.PublishedAt == null),
                    a.Posts.Where(p => !p.IsDeleted && p.PublishedAt != null)
                        .Sum(p => (long?)p.WordCount) ?? 0,
                    a.Posts.Where(p => !p.IsDeleted && p.PublishedAt != null).Max(p => p.PublishedAt)))
                .ToListAsync(cancellationToken);

            // Top N 只取 10 条；Include 当前分类/标签（文章软删/改标题后按当前状态归属，与方案一致）
            var topEntities = await published
                .Include(p => p.Category)
                .Include(p => p.Tags)
                .OrderByDescending(p => p.ViewCount)
                .ThenByDescending(p => p.PublishedAt)
                .ThenBy(p => p.Id)
                .Take(query.TopN)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var topPosts = topEntities
                .Select(p => new ContentTopPostDto(
                    p.Id,
                    p.Title,
                    p.Slug,
                    p.Category?.Name,
                    p.Tags
                        .Where(t => !t.IsDeleted)
                        .Select(t => t.Name)
                        .OrderBy(n => n, StringComparer.Ordinal)
                        .ToList(),
                    p.ViewCount,
                    p.WordCount,
                    p.PublishedAt))
                .ToList();

            var zeroViewBase = published.Where(p => p.ViewCount == 0);
            var zeroViewCount = await zeroViewBase.CountAsync(cancellationToken);
            var zeroViewPosts = await zeroViewBase
                .OrderByDescending(p => p.PublishedAt)
                .ThenBy(p => p.Id)
                .Take(query.ListLimit)
                .Select(p => new ContentPostListItemDto(
                    p.Id,
                    p.Title,
                    p.Slug,
                    p.Category != null ? p.Category.Name : null,
                    p.ViewCount,
                    p.WordCount,
                    p.PublishedAt))
                .ToListAsync(cancellationToken);

            var staleBase = published.Where(p => (p.UpdatedAt ?? p.PublishedAt) < query.StaleCutoffUtc);
            var staleCount = await staleBase.CountAsync(cancellationToken);
            var stalePosts = await staleBase
                .OrderBy(p => p.UpdatedAt ?? p.PublishedAt)
                .ThenBy(p => p.Id)
                .Take(query.ListLimit)
                .Select(p => new ContentStaleRow(
                    p.Id,
                    p.Title,
                    p.Slug,
                    p.Category != null ? p.Category.Name : null,
                    p.PublishedAt,
                    p.UpdatedAt,
                    p.UpdatedAt ?? p.PublishedAt!.Value,
                    p.ViewCount))
                .ToListAsync(cancellationToken);

            var drafts = await posts
                .Where(p => p.PublishedAt == null)
                .OrderBy(p => p.UpdatedAt ?? p.CreatedAt)
                .ThenBy(p => p.Id)
                .Take(query.ListLimit)
                .Select(p => new ContentDraftRow(
                    p.Id,
                    p.Title,
                    p.Slug,
                    p.CreatedAt,
                    p.UpdatedAt,
                    p.UpdatedAt ?? p.CreatedAt,
                    p.WordCount))
                .ToListAsync(cancellationToken);

            return new DashboardContentData(
                publishedCount,
                draftCount,
                totalWords,
                historicalViews,
                categoryCount,
                tagCount,
                collectionCount,
                authorCount,
                userCount,
                activeUserCount,
                adminUserCount,
                authorUserCount,
                publishedDates,
                categories,
                tags,
                collections,
                authors,
                topPosts,
                zeroViewCount,
                zeroViewPosts,
                staleCount,
                stalePosts,
                drafts);
        }

        // ------------------------------------------------------------------ seo

        public async Task<DashboardSeoData> GetSeoAsync(CancellationToken cancellationToken = default)
        {
            var publishedPosts = await _context.Posts.AsNoTracking()
                .Where(p => p.PublishedAt != null)
                .OrderByDescending(p => p.PublishedAt)
                .ThenBy(p => p.Id)
                .Select(p => new SeoPostAuditRow(
                    p.Id,
                    p.Title,
                    p.Slug,
                    p.SeoTitle,
                    p.MetaDescription,
                    p.OgImage,
                    p.PublishedAt))
                .ToListAsync(cancellationToken);

            var categories = await _context.Categories.AsNoTracking()
                .OrderBy(c => c.Name)
                .ThenBy(c => c.Id)
                .Select(c => new SeoEntityRow(c.Id, c.Name, c.Slug))
                .ToListAsync(cancellationToken);

            var tags = await _context.Tags.AsNoTracking()
                .OrderBy(t => t.Name)
                .ThenBy(t => t.Id)
                .Select(t => new SeoEntityRow(t.Id, t.Name, t.Slug))
                .ToListAsync(cancellationToken);

            var collections = await _context.Collections.AsNoTracking()
                .OrderBy(c => c.SortOrder)
                .ThenBy(c => c.Title)
                .ThenBy(c => c.Id)
                .Select(c => new SeoEntityRow(c.Id, c.Title, c.Slug))
                .ToListAsync(cancellationToken);

            return new DashboardSeoData(publishedPosts, categories, tags, collections);
        }

        // ------------------------------------------------------------------ ops

        public async Task<DashboardOpsData> GetOpsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default)
        {
            var events = _context.AnalyticsEvents.AsNoTracking();
            var totalEventCount = await events.LongCountAsync(cancellationToken);
            var earliestEventAt = await events.MinAsync(e => (DateTimeOffset?)e.OccurredAt, cancellationToken);
            var latestEventAt = await events.MaxAsync(e => (DateTimeOffset?)e.OccurredAt, cancellationToken);
            var eventsInRange = await events
                .CountAsync(e => e.OccurredAt >= fromUtc && e.OccurredAt < toUtc, cancellationToken);

            var users = _context.Users.AsNoTracking();
            var accountTotal = await users.CountAsync(cancellationToken);
            var accountActive = await users.CountAsync(u => u.IsActive, cancellationToken);
            var accountAdmins = await users.CountAsync(u => u.Role == UserRole.Admin, cancellationToken);
            var accountAuthors = await users.CountAsync(u => u.Role == UserRole.Author, cancellationToken);
            var latestLoginAt = await users.MaxAsync(u => u.LastLoginAt, cancellationToken);

            var externalLoginGroups = await _context.ExternalLogins.AsNoTracking()
                .GroupBy(e => e.Provider)
                .Select(g => new
                {
                    Provider = g.Key,
                    BindingCount = g.Count(),
                    LastLoginAt = g.Max(e => e.LastLoginAt),
                })
                .ToListAsync(cancellationToken);

            var externalLogins = externalLoginGroups
                .OrderBy(g => g.Provider.ToString(), StringComparer.Ordinal)
                .Select(g => new OpsExternalLoginDto(g.Provider.ToString(), g.BindingCount, g.LastLoginAt))
                .ToList();

            var authorCount = await _context.Authors.CountAsync(cancellationToken);
            var linkedAuthorCount = await users
                .Where(u => u.AuthorId != null)
                .Select(u => u.AuthorId!.Value)
                .Distinct()
                .CountAsync(cancellationToken);

            return new DashboardOpsData(
                totalEventCount,
                earliestEventAt,
                latestEventAt,
                eventsInRange,
                accountTotal,
                accountActive,
                accountAdmins,
                accountAuthors,
                latestLoginAt,
                externalLogins,
                authorCount,
                linkedAuthorCount);
        }
    }
}
