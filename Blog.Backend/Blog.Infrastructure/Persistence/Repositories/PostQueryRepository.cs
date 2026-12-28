using Blog.Application.Common;
using Blog.Application.Interfaces;
using Blog.Application.Services.Post;
using Blog.Application.Services.Seo;
using Blog.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Blog.Infrastructure.Persistence.Repositories
{
    /// <summary>
    /// 文章只读查询：直接投影为 DTO，列表页不加载 Content 全文
    /// </summary>
    public class PostQueryRepository : IPostQueryRepository
    {
        /// <summary>中文全文检索配置名（由迁移创建）</summary>
        private const string ChineseTextSearchConfig = "chinese";

        private readonly BlogDbContext _context;

        public PostQueryRepository(BlogDbContext context)
        {
            _context = context;
        }

        public async Task<PagedResult<PostCardDto>> GetPagedAsync(PostQueryRequest query, CancellationToken cancellationToken = default)
        {
            var source = _context.Posts.AsNoTracking().Where(p => !p.IsDeleted);
            if (!query.IncludeUnpublished)
            {
                source = source.Where(p => p.PublishedAt != null);
            }

            var keyword = string.IsNullOrWhiteSpace(query.Keyword) ? null : query.Keyword.Trim();

            if (keyword is not null)
                return await GetPagedByRelevanceAsync(query, keyword, cancellationToken);

            source = ApplyFilters(source, query);

            var total = await source.CountAsync(cancellationToken);

            var items = await source
                .OrderByDescending(p => p.PublishedAt)
                .ThenByDescending(p => p.Id)
                .Skip((query.Page - 1) * query.PageSize)
                .Take(query.PageSize)
                .Select(ProjectCard())
                .ToListAsync(cancellationToken);

            return PagedResult<PostCardDto>.Create(items, query.Page, query.PageSize, total);
        }

        /// <summary>
        /// 关键词检索 + **相关度排序**。
        ///
        /// 实现要点：把 <c>ts_rank</c> 作为**投影列**算出来，而不是在原生 SQL 里直接 ORDER BY。
        /// 这样做的原因是保留可组合性：
        ///   - 原生 SQL 只负责「匹配 + 打分」，外层用 <c>Contains</c> 关联回 Posts
        ///   - 分类 / 标签 / 专栏 / 作者 / 状态 / 归属等过滤仍只由 <see cref="ApplyFilters"/> 表达
        ///   - **先过滤、再按相关度排序、最后分页**：先取过滤后的 Id 集合，再按 rankedIds
        ///     的名次顺序排列，最后 Skip/Take；因此 total、页内条数与跨页集合都基于过滤后的结果
        ///   - 若在原生 SQL 里直接 ORDER BY + LIMIT，这些过滤就无法安全叠加
        ///
        /// 关于 <c>ts_rank</c> 的一个坑：PostgreSQL 里 ts_rank 属于窗口函数类，
        /// **不能直接写进 WHERE**（会报 0A000 window functions are not allowed in WHERE），
        /// 因此这里用 **CTE** 先把分数算出来，再在外层 ORDER BY。
        ///
        /// 排序规则：相关度降序 → 发布时间降序 → Id 降序（保证分页稳定）。
        /// 权重来自生成列：标题 A &gt; 摘要 B &gt; 正文 C（见 BlogDbContext 的 SearchVector 定义）。
        /// </summary>
        private async Task<PagedResult<PostCardDto>> GetPagedByRelevanceAsync(
            PostQueryRequest query, string keyword, CancellationToken cancellationToken)
        {
            // 用 Database.SqlQuery<T> 直接拿「按相关度排好序的 Id 列表」：
            //   - 它是 EF Core 7+ 的标量原生查询，**不需要映射实体类型**，
            //     因此不会引入 keyless entity 的模型/迁移负担，
            //     也不会触发「keyless entity 无法关联投影」的翻译错误。
            //   - 参数由 SqlQuery 自动参数化，不存在注入。
            //   - 配置名必须显式 ::regconfig 转型，否则报
            //     42883: function plainto_tsquery(text, text) does not exist
            var config = ChineseTextSearchConfig;
            var rankedIds = await _context.Database
                .SqlQuery<Guid>($@"
                    WITH ranked AS (
                        SELECT
                            p.""Id"" AS ""Value"",
                            ts_rank(p.""SearchVector"", plainto_tsquery({config}::regconfig, {keyword})) AS rank
                        FROM ""Posts"" AS p
                        WHERE p.""SearchVector"" @@ plainto_tsquery({config}::regconfig, {keyword})
                    )
                    SELECT r.""Value"" FROM ranked AS r
                    ORDER BY r.rank DESC, r.""Value"" DESC")
                .ToListAsync(cancellationToken);

            // 保留 EF 能关联的写法：Id IN (...)。
            // 之前试过用 join keyless 实体来带出 rank 列，但 EF 在 join 之后
            // 投影 Tags 集合时会报「cannot correlate on keyless entity type」——
            // 因为 keyless 类型无法唯一标识父行。Contains 形式不引入新实体，翻译是安全的。
            var source = _context.Posts
                .AsNoTracking()
                .Where(p => !p.IsDeleted && rankedIds.Contains(p.Id));

            if (!query.IncludeUnpublished)
                source = source.Where(p => p.PublishedAt != null);

            source = ApplyFilters(source, query);

            // ⚠️ 分页必须发生在过滤**之后**。
            //
            // 旧实现先对未过滤的 rankedIds 做 Skip/Take 得到 pageIds，再拿 pageIds
            // 回查被过滤后的 source：只要 keyword 与任一过滤条件（分类 / 标签 / 专栏 /
            // 作者 / 状态 / 归属）组合，被过滤掉的命中仍占着 rankedIds 里的页码位置，
            // 于是出现「本页变少或空页、总数与页数对不上、跨页漏数据」。
            //
            // 修正后：先取「命中 + 过滤后」的 Id 集合，再按 rankedIds 的名次顺序排列
            // （rankedIds 已按 ts_rank DESC, Id DESC 排好），最后才 Skip/Take。
            // 过滤条件仍只由 ApplyFilters 一处表达，不做原生 SQL 的二次翻译。
            var filteredIdSet = (await source
                    .Select(p => p.Id)
                    .ToListAsync(cancellationToken))
                .ToHashSet();

            // 过滤后的 Id 按相关度顺序排列；不在命中集合里的 Id 不可能进 filteredIdSet
            var orderedIds = rankedIds.Where(filteredIdSet.Contains).ToList();

            var total = orderedIds.Count;

            if (total == 0)
                return PagedResult<PostCardDto>.Create([], query.Page, query.PageSize, total);

            var pageIds = orderedIds
                .Skip((query.Page - 1) * query.PageSize)
                .Take(query.PageSize)
                .ToList();

            if (pageIds.Count == 0)
                return PagedResult<PostCardDto>.Create([], query.Page, query.PageSize, total);

            // 取本页数据（数据库不保证返回顺序，下面再按相关度重排）
            var items = await source
                .Where(p => pageIds.Contains(p.Id))
                .Select(ProjectCard())
                .ToListAsync(cancellationToken);

            // 按相关度排序：真正决定顺序的是 pageIds 的下标。
            // 在内存里排（每页至多 pageSize 条）比让 EF 去翻译 ts_rank 排序更简单可靠，
            // 代价可忽略（列表中不加载 Content 全文）。
            var order = pageIds
                .Select((id, index) => (id, index))
                .ToDictionary(x => x.id, x => x.index);
            items.Sort((a, b) => order[a.Id].CompareTo(order[b.Id]));

            return PagedResult<PostCardDto>.Create(items, query.Page, query.PageSize, total);
        }

        /// <summary>列表卡片投影（非检索路径与检索路径共用，避免两处字段不同步）</summary>
        private static System.Linq.Expressions.Expression<Func<Post, PostCardDto>> ProjectCard() =>
            p => new PostCardDto(
                p.Id,
                p.Title,
                p.Slug,
                p.Summary,
                p.CoverImage,
                p.CategoryId,
                p.Category != null ? p.Category.Name : null,
                p.Category != null ? p.Category.Slug : null,
                p.Tags.Select(t => new TagBriefDto(t.Id, t.Name, t.Slug)).ToList(),
                p.CollectionLinks
                    .OrderBy(l => l.SortOrder)
                    .Select(l => new CollectionBriefDto(l.CollectionId, l.Collection!.Title, l.Collection.Slug))
                    .ToList(),
                p.PublishedAt,
                p.ViewCount);

        public async Task<PostDetailDto?> GetDetailAsync(Guid id, CancellationToken cancellationToken = default)
        {
            return await _context.Posts
                .AsNoTracking()
                .Where(p => p.Id == id)
                .Select(ProjectDetail())
                .FirstOrDefaultAsync(cancellationToken);
        }

        /// <summary>按 slug 取已发布文章详情（公开只读；草稿/软删返回 null）</summary>
        public async Task<PostDetailDto?> GetDetailBySlugAsync(string slug, CancellationToken cancellationToken = default)
        {
            return await _context.Posts
                .AsNoTracking()
                .Where(p => p.Slug == slug && p.PublishedAt != null)
                .Select(ProjectDetail())
                .FirstOrDefaultAsync(cancellationToken);
        }

        /// <summary>sitemap/RSS 用的已发布文章（不含正文；草稿/软删被过滤）</summary>
        public async Task<List<SeoPostEntryDto>> GetPublishedForSeoAsync(int? take, CancellationToken cancellationToken = default)
        {
            IQueryable<SeoPostEntryDto> query = _context.Posts
                .AsNoTracking()
                .Where(p => p.PublishedAt != null && p.Slug != "")
                .OrderByDescending(p => p.PublishedAt)
                .ThenByDescending(p => p.Id)
                .Select(p => new SeoPostEntryDto(
                    p.Id,
                    p.Title,
                    p.Slug,
                    p.Summary,
                    p.PublishedAt,
                    p.UpdatedAt));

            if (take.HasValue)
                query = query.Take(take.Value);

            return await query.ToListAsync(cancellationToken);
        }

        /// <summary>slug 回填候选（全部未软删文章，由应用层按 fallback 形态过滤）</summary>
        public async Task<List<SlugBackfillCandidate>> GetSlugBackfillCandidatesAsync(
            CancellationToken cancellationToken = default)
        {
            return await _context.Posts
                .AsNoTracking()
                .OrderBy(p => p.CreatedAt)
                .ThenBy(p => p.Id)
                .Select(p => new SlugBackfillCandidate(p.Id, p.Slug, p.Title))
                .ToListAsync(cancellationToken);
        }

        /// <summary>详情投影（Id 路径与 slug 路径共用，避免字段漂移）</summary>
        private static System.Linq.Expressions.Expression<Func<Post, PostDetailDto>> ProjectDetail() =>
            p => new PostDetailDto(
                p.Id,
                p.Title,
                p.Slug,
                p.Content,
                p.Summary,
                p.CoverImage,
                p.SeoTitle,
                p.MetaDescription,
                p.OgImage,
                p.CategoryId,
                p.Category != null ? p.Category.Name : null,
                p.Category != null ? p.Category.Slug : null,
                p.Tags.Select(t => new TagBriefDto(t.Id, t.Name, t.Slug)).ToList(),
                p.CollectionLinks
                    .OrderBy(l => l.SortOrder)
                    .Select(l => new CollectionBriefDto(l.CollectionId, l.Collection!.Title, l.Collection.Slug))
                    .ToList(),
                p.AuthorId ?? Guid.Empty,
                p.Author != null ? p.Author.Name : null,
                p.Author != null ? p.Author.Avatar : null,
                p.CreatedByUserId,
                p.PublishedAt,
                p.UpdatedAt,
                p.ViewCount,
                p.WordCount,
                p.Version);

        public async Task<List<ArchiveGroupDto>> GetArchivesAsync(CancellationToken cancellationToken = default)
        {
            var published = await _context.Posts
                .AsNoTracking()
                .Where(p => p.PublishedAt != null)
                .OrderByDescending(p => p.PublishedAt)
                // 与归档分页的分组内排序保持一致：发布时间相同时按 Id 降序稳定排序
                .ThenByDescending(p => p.Id)
                .Select(p => new { p.Id, p.Title, p.Slug, PublishedAt = p.PublishedAt!.Value })
                .ToListAsync(cancellationToken);

            return published
                .GroupBy(p => new { p.PublishedAt.Year, p.PublishedAt.Month })
                .OrderByDescending(g => g.Key.Year)
                .ThenByDescending(g => g.Key.Month)
                .Select(g => new ArchiveGroupDto(
                    g.Key.Year,
                    g.Key.Month,
                    g.Select(p => new ArchiveItemDto(p.Id, p.Title, p.Slug, p.PublishedAt)).ToList()))
                .ToList();
        }

        /// <summary>
        /// 归档分页（按月份组分页）。
        ///
        /// <para>分组与计数在数据库端按 UTC 年月聚合完成（与现有 <see cref="GetArchivesAsync"/>
        /// 读回 timestamptz 后按 <c>DateTimeOffset.Year/Month</c> 分组的口径一致），
        /// 只取当前页月份组对应的文章，不把全部已发布文章加载进内存。</para>
        /// </summary>
        public async Task<ArchivePageDto> GetArchivesPagedAsync(int page, int pageSize, CancellationToken cancellationToken = default)
        {
            // 显式 AT TIME ZONE 'UTC'：不依赖数据库会话时区，与 Npgsql 读回 timestamptz
            // （DateTimeOffset 偏移固定为 +00:00）后的 Year/Month 口径一致。
            // 原生 SQL 不经过 EF 全局查询过滤器，因此这里显式带上 IsDeleted 条件。
            var groups = await _context.Database
                .SqlQuery<ArchiveMonthGroup>($@"
                    SELECT
                        EXTRACT(YEAR FROM p.""PublishedAt"" AT TIME ZONE 'UTC')::int AS ""Year"",
                        EXTRACT(MONTH FROM p.""PublishedAt"" AT TIME ZONE 'UTC')::int AS ""Month"",
                        COUNT(*)::int AS ""Count""
                    FROM ""Posts"" AS p
                    WHERE p.""IsDeleted"" = false AND p.""PublishedAt"" IS NOT NULL
                    GROUP BY 1, 2
                    ORDER BY 1 DESC, 2 DESC")
                .ToListAsync(cancellationToken);

            var totalGroups = groups.Count;
            var totalPosts = groups.Sum(g => g.Count);

            var offset = (long)(page - 1) * pageSize;
            if (offset >= totalGroups)
            {
                return new ArchivePageDto(
                    totalPosts,
                    totalGroups,
                    page,
                    pageSize,
                    HasMore: false,
                    Groups: []);
            }

            var pageGroups = groups.Skip((int)offset).Take(pageSize).ToList();
            var first = pageGroups[0];
            var last = pageGroups[^1];

            // 当前页的月份组在完整组列表（年降序、月降序）中连续，
            // 因此 [最旧组月初, 最新组下月初) 恰好覆盖这些组的文章：
            // 中间月份若没有文章就不会出现在组列表里，自然也没有文章落在该范围。
            var rangeStart = new DateTimeOffset(last.Year, last.Month, 1, 0, 0, 0, TimeSpan.Zero);
            var rangeEnd = new DateTimeOffset(first.Year, first.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(1);

            var posts = await _context.Posts
                .AsNoTracking()
                .Where(p => p.PublishedAt != null
                            && p.PublishedAt >= rangeStart
                            && p.PublishedAt < rangeEnd)
                .OrderByDescending(p => p.PublishedAt)
                .ThenByDescending(p => p.Id)
                .Select(p => new ArchiveItemDto(p.Id, p.Title, p.Slug, p.PublishedAt!.Value))
                .ToListAsync(cancellationToken);

            // 用读回值的 UTC 年月分组，与 SQL 的 UTC 年月键保持同一口径
            var byMonth = posts
                .GroupBy(p => (p.PublishedAt.Year, p.PublishedAt.Month))
                .ToDictionary(g => g.Key, g => g.ToList());

            var pageGroupDtos = pageGroups
                .Select(g => new ArchiveGroupDto(
                    g.Year,
                    g.Month,
                    byMonth.TryGetValue((g.Year, g.Month), out var items) ? items : []))
                .ToList();

            var hasMore = (long)page * pageSize < totalGroups;
            return new ArchivePageDto(totalPosts, totalGroups, page, pageSize, hasMore, pageGroupDtos);
        }

        /// <summary>数据库端按 UTC 年月聚合的中间行（仅用于归档分页的组列表查询）</summary>
        public sealed record ArchiveMonthGroup(int Year, int Month, int Count);

        /// <summary>
        /// 纯文章查询的过滤条件。
        /// 非检索路径与检索路径共用这一处（检索路径在按相关度分页之前调用），
        /// 新增过滤条件只需要改这里。
        /// </summary>
        private static IQueryable<Post> ApplyFilters(IQueryable<Post> source, PostQueryRequest query)
        {
            if (query.CategoryId.HasValue)
                source = source.Where(p => p.CategoryId == query.CategoryId.Value);

            if (query.TagId.HasValue)
                source = source.Where(p => p.Tags.Any(t => t.Id == query.TagId.Value));

            if (query.CollectionId.HasValue)
                source = source.Where(p => p.CollectionLinks.Any(l => l.CollectionId == query.CollectionId.Value));

            if (query.AuthorId.HasValue)
                source = source.Where(p => p.AuthorId == query.AuthorId.Value);

            // 作者工作区：只看自己创建的
            if (query.OwnedByUserId.HasValue)
                source = source.Where(p => p.CreatedByUserId == query.OwnedByUserId.Value);

            // 发布状态：只在 IncludeUnpublished 已决定的可见范围内收窄，不会放宽范围。
            //   - IncludeUnpublished=false 时 source 已限定 PublishedAt != null，
            //     此处 Published=false 再要求 PublishedAt == null → 空集（安全的 0 条）
            //   - IncludeUnpublished=true 时：true=只看已发布，false=只看草稿
            if (query.Published.HasValue)
            {
                var wantPublished = query.Published.Value;
                source = wantPublished
                    ? source.Where(p => p.PublishedAt != null)
                    : source.Where(p => p.PublishedAt == null);
            }

            return source;
        }
    }
}
