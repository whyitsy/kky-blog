using System.Globalization;
using Blog.Application.Common;
using Blog.Application.Common.Exceptions;
using Blog.Application.Interfaces;
using Blog.Application.Services.Analytics;
using Blog.Application.Services.Seo;
using Blog.Application.Services.Site;
using Microsoft.Extensions.Options;

namespace Blog.Application.Services.Dashboard
{
    /// <summary>
    /// 后台数据看板的「现有数据 / 站内 SEO / 采集管道」编排。
    ///
    /// <para><b>口径边界</b>：这里的「历史累计浏览」只读 <c>Posts.ViewCount</c>（旧口径），
    /// 与新埋点的 PV/有效阅读/读完完全分开，不混算；SEO 只读站内字段与公开 sitemap 规则，
    /// 不接 Search Console/Bing/百度；运维占位只读匿名事件表与现有账号表，不伪造 4xx/登录失败。</para>
    /// </summary>
    public sealed class DashboardService : IDashboardService
    {
        /// <summary>异常/缺失列表最多返回条数（计数始终为全量）</summary>
        public const int ListLimit = 50;

        public const int DefaultStaleMonths = 12;
        public const int MinStaleMonths = 1;
        public const int MaxStaleMonths = 120;

        /// <summary>发布节奏至少覆盖最近 24 个自然月</summary>
        public const int MonthlyBuckets = 24;

        private const int StaticSitemapPageCount = 6;
        private const string Phase3 = "Phase 3";

        internal const string HistoricalViewsNote =
            "历史累计浏览为旧口径：来自 Posts.ViewCount（仅已发布文章），与新埋点 PV/文章打开/有效阅读口径独立，不能相加或互相换算。";

        private readonly IDashboardQueryRepository _query;
        private readonly IAnalyticsQueryRepository _analyticsQuery;
        private readonly IPostQueryRepository _postQuery;
        private readonly ICategoryQueryRepository _categoryQuery;
        private readonly ITagQueryRepository _tagQuery;
        private readonly ICollectionQueryRepository _collectionQuery;
        private readonly ISiteService _siteService;
        private readonly ICacheService _cache;
        private readonly AnalyticsOptions _options;
        private readonly SiteOptions _siteOptions;
        private readonly TimeProvider _timeProvider;

        public DashboardService(
            IDashboardQueryRepository query,
            IAnalyticsQueryRepository analyticsQuery,
            IPostQueryRepository postQuery,
            ICategoryQueryRepository categoryQuery,
            ITagQueryRepository tagQuery,
            ICollectionQueryRepository collectionQuery,
            ISiteService siteService,
            ICacheService cache,
            AnalyticsOptions options,
            IOptions<SiteOptions> siteOptions,
            TimeProvider timeProvider)
        {
            _query = query;
            _analyticsQuery = analyticsQuery;
            _postQuery = postQuery;
            _categoryQuery = categoryQuery;
            _tagQuery = tagQuery;
            _collectionQuery = collectionQuery;
            _siteService = siteService;
            _cache = cache;
            _options = options;
            _siteOptions = siteOptions.Value;
            _timeProvider = timeProvider;
        }

        private TimeSpan CacheTtl => TimeSpan.FromSeconds(_options.CacheTtlSeconds);

        private AnalyticsDateRange ParseRange(string? from, string? to) =>
            AnalyticsDateRange.Parse(from, to, _options, _timeProvider.GetUtcNow());

        // ------------------------------------------------------------------ content

        public async Task<DashboardContentDto> GetContentAsync(
            string? from, string? to, string? staleMonths, CancellationToken cancellationToken = default)
        {
            var range = ParseRange(from, to);
            var months = ParseStaleMonths(staleMonths);

            return await _cache.GetOrCreateAsync(
                CacheKeys.AnalyticsContent(range.From, range.To, range.Timezone, months),
                token => BuildContentAsync(range, months, token),
                CacheTtl,
                cacheNull: false,
                cancellationToken) ?? throw new InvalidOperationException("content 聚合结果为空");
        }

        private async Task<DashboardContentDto> BuildContentAsync(
            AnalyticsDateRange range, int staleMonths, CancellationToken ct)
        {
            var nowUtc = _timeProvider.GetUtcNow();
            var timeZone = TimeZoneInfo.FindSystemTimeZoneById(range.Timezone);

            // 发布节奏：覆盖 range.To 所在月及往前共 24 个自然月；
            // 发布数只统计到 range.To 当天结束（自定义历史区间不会偷看之后的数据）。
            var endMonth = new DateOnly(range.To.Year, range.To.Month, 1);
            var startMonth = endMonth.AddMonths(-(MonthlyBuckets - 1));
            var monthlyFromUtc = range.LocalDateToUtc(startMonth);
            var windowFromUtc = range.FromUtc < monthlyFromUtc ? range.FromUtc : monthlyFromUtc;

            var data = await _query.GetContentAsync(
                new DashboardContentQuery(
                    windowFromUtc,
                    range.ToUtc,
                    nowUtc.AddMonths(-staleMonths),
                    ListLimit,
                    _options.TopN),
                ct);

            var siteStats = await _siteService.GetStatsAsync(ct);

            var countsByMonth = new Dictionary<DateOnly, int>();
            var publishedInRange = 0;
            foreach (var publishedAt in data.PublishedAtInWindow)
            {
                if (publishedAt >= range.FromUtc && publishedAt < range.ToUtc)
                    publishedInRange++;

                var local = TimeZoneInfo.ConvertTime(publishedAt, timeZone);
                var month = new DateOnly(local.Year, local.Month, 1);
                if (month < startMonth || month > endMonth) continue;
                countsByMonth[month] = countsByMonth.GetValueOrDefault(month) + 1;
            }

            var monthly = new List<MonthlyPublishingDto>(MonthlyBuckets);
            for (var month = startMonth; month <= endMonth; month = month.AddMonths(1))
            {
                monthly.Add(new MonthlyPublishingDto(
                    month.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    countsByMonth.GetValueOrDefault(month)));
            }

            var categories = data.Categories
                .OrderByDescending(c => c.PublishedPostCount)
                .ThenBy(c => c.Name, StringComparer.Ordinal)
                .ThenBy(c => c.Id)
                .ToList();

            var tags = data.Tags
                .OrderByDescending(t => t.PublishedPostCount)
                .ThenBy(t => t.Name, StringComparer.Ordinal)
                .ThenBy(t => t.Id)
                .ToList();

            var collections = data.Collections
                .OrderBy(c => c.SortOrder)
                .ThenBy(c => c.Title, StringComparer.Ordinal)
                .ThenBy(c => c.Id)
                .ToList();

            var authors = data.Authors
                .OrderByDescending(a => a.PublishedCount)
                .ThenByDescending(a => a.TotalWordCount)
                .ThenBy(a => a.Name, StringComparer.Ordinal)
                .ThenBy(a => a.Id)
                .ToList();

            var unusedTags = tags
                .Where(t => t.PublishedPostCount == 0)
                .OrderBy(t => t.Name, StringComparer.Ordinal)
                .ThenBy(t => t.Id)
                .Select(t => new ContentUnusedTagDto(t.Id, t.Name, t.Slug))
                .ToList();

            var todayLocal = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, timeZone).DateTime);

            var stalePosts = data.StalePosts
                .Select(row => new ContentStalePostDto(
                    row.Id,
                    row.Title,
                    row.Slug,
                    row.CategoryName,
                    row.PublishedAt,
                    row.UpdatedAt,
                    row.LastActivityAt,
                    DaysBetween(todayLocal, row.LastActivityAt, timeZone),
                    row.HistoricalViewCount))
                .OrderByDescending(p => p.DaysSinceUpdate)
                .ThenBy(p => p.Id)
                .ToList();

            var drafts = data.Drafts
                .Select(row => new ContentDraftItemDto(
                    row.Id,
                    row.Title,
                    row.Slug,
                    row.CreatedAt,
                    row.UpdatedAt,
                    row.LastActivityAt,
                    DaysBetween(todayLocal, row.LastActivityAt, timeZone),
                    row.WordCount))
                .OrderByDescending(d => d.AgeDays)
                .ThenBy(d => d.Id)
                .ToList();

            var stock = new ContentStockDto(
                data.PublishedCount,
                data.DraftCount,
                data.TotalWordCount,
                data.PublishedCount > 0
                    ? (int)Math.Round((double)data.TotalWordCount / data.PublishedCount, MidpointRounding.AwayFromZero)
                    : 0,
                siteStats.SiteDays,
                data.CategoryCount,
                data.TagCount,
                data.CollectionCount,
                data.AuthorCount,
                data.UserCount,
                data.ActiveUserCount,
                data.AdminUserCount,
                data.AuthorUserCount,
                data.HistoricalViewTotal,
                publishedInRange);

            return new DashboardContentDto(
                range.ToDto(),
                range.Timezone,
                nowUtc,
                stock,
                monthly,
                categories,
                tags,
                collections,
                authors,
                data.TopPosts,
                data.ZeroViewCount,
                data.ZeroViewPosts,
                data.StaleCount,
                staleMonths,
                stalePosts,
                drafts,
                unusedTags,
                ListLimit,
                HistoricalViewsNote);
        }

        private static int DaysBetween(DateOnly today, DateTimeOffset at, TimeZoneInfo timeZone)
        {
            var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, timeZone).DateTime);
            return Math.Max(0, today.DayNumber - localDate.DayNumber);
        }

        internal static int ParseStaleMonths(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DefaultStaleMonths;

            if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                || value < MinStaleMonths
                || value > MaxStaleMonths)
            {
                throw new BusinessException(
                    $"staleMonths 必须是 {MinStaleMonths} 到 {MaxStaleMonths} 之间的整数",
                    ErrorCodes.InvalidArgument);
            }

            return value;
        }

        // ------------------------------------------------------------------ seo

        public async Task<DashboardSeoDto> GetSeoAsync(CancellationToken cancellationToken = default)
        {
            var baseUrl = _siteOptions.IsValidBaseUrl() ? _siteOptions.BaseUrl : null;

            return await _cache.GetOrCreateAsync(
                CacheKeys.AnalyticsSeo(baseUrl ?? string.Empty),
                token => BuildSeoAsync(baseUrl, token),
                CacheTtl,
                cacheNull: false,
                cancellationToken) ?? throw new InvalidOperationException("seo 聚合结果为空");
        }

        private async Task<DashboardSeoDto> BuildSeoAsync(string? baseUrl, CancellationToken ct)
        {
            var data = await _query.GetSeoAsync(ct);
            var config = await _siteService.GetConfigAsync(ct);

            // sitemap 统计与公开 /sitemap.xml 使用完全相同的查询与拼接规则（SeoService）
            var seoPosts = await _postQuery.GetPublishedForSeoAsync(take: null, cancellationToken: ct);
            var seoCategories = await _categoryQuery.GetForSeoAsync(ct);
            var seoTags = await _tagQuery.GetForSeoAsync(ct);
            var seoCollections = await _collectionQuery.GetAllAsync(includeUnpublished: false, cancellationToken: ct);

            var posts = data.PublishedPosts;
            var categories = data.Categories;
            var tags = data.Tags;
            var collections = data.Collections;

            var missingSlug = posts.Where(p => string.IsNullOrWhiteSpace(p.Slug)).ToList();
            var missingSeoTitle = posts.Where(p => string.IsNullOrWhiteSpace(p.SeoTitle)).ToList();
            var missingMetaDescription = posts.Where(p => string.IsNullOrWhiteSpace(p.MetaDescription)).ToList();
            var missingOgImage = posts.Where(p => string.IsNullOrWhiteSpace(p.OgImage)).ToList();

            var postAudit = new SeoPostAuditDto(
                posts.Count,
                missingSlug.Count,
                missingSlug.Take(ListLimit).Select(ToIssue).ToList(),
                missingSeoTitle.Count,
                missingSeoTitle.Take(ListLimit).Select(ToIssue).ToList(),
                missingMetaDescription.Count,
                missingMetaDescription.Take(ListLimit).Select(ToIssue).ToList(),
                missingOgImage.Count,
                missingOgImage.Take(ListLimit).Select(ToIssue).ToList());

            var categoriesMissingSlug = categories.Where(c => string.IsNullOrWhiteSpace(c.Slug)).ToList();
            var tagsMissingSlug = tags.Where(t => string.IsNullOrWhiteSpace(t.Slug)).ToList();
            var collectionsMissingSlug = collections.Where(c => string.IsNullOrWhiteSpace(c.Slug)).ToList();

            var slugAudit = new SeoSlugAuditDto(
                categories.Count,
                categoriesMissingSlug.Count,
                categoriesMissingSlug.Take(ListLimit).Select(c => ToSlugIssue(c.Id, c.Name, c.Slug)).ToList(),
                tags.Count,
                tagsMissingSlug.Count,
                tagsMissingSlug.Take(ListLimit).Select(t => ToSlugIssue(t.Id, t.Name, t.Slug)).ToList(),
                collections.Count,
                collectionsMissingSlug.Count,
                collectionsMissingSlug.Take(ListLimit).Select(c => ToSlugIssue(c.Id, c.Name, c.Slug)).ToList());

            var collectionUrlCount = seoCollections.Count(c => !string.IsNullOrWhiteSpace(c.Slug));
            var categoryUrlCount = seoCategories.Count(c => !string.IsNullOrWhiteSpace(c.Slug));
            var tagUrlCount = seoTags.Count(t => !string.IsNullOrWhiteSpace(t.Slug));
            var postUrlCount = seoPosts.Count(p => !string.IsNullOrWhiteSpace(p.Slug));

            DateTimeOffset? lastModified = seoPosts.Count == 0
                ? null
                : seoPosts
                    .Select(p => p.UpdatedAt ?? p.PublishedAt)
                    .Where(d => d.HasValue)
                    .Select(d => d!.Value)
                    .DefaultIfEmpty()
                    .Max();

            var sitemap = new SitemapStatusDto(
                StaticSitemapPageCount + collectionUrlCount + categoryUrlCount + tagUrlCount + postUrlCount,
                StaticSitemapPageCount,
                collectionUrlCount,
                categoryUrlCount,
                tagUrlCount,
                postUrlCount,
                lastModified);

            var site = new SeoSiteSettingsDto(
                config.SiteName,
                !string.IsNullOrWhiteSpace(config.SiteDescription),
                !string.IsNullOrWhiteSpace(config.SiteDefaultOgImage),
                !string.IsNullOrWhiteSpace(config.SiteVerificationGoogle),
                !string.IsNullOrWhiteSpace(config.SiteVerificationBing),
                !string.IsNullOrWhiteSpace(config.SiteVerificationBaidu));

            var prefix = baseUrl ?? string.Empty;
            var links = new SeoLinksDto(
                baseUrl,
                $"{prefix}/sitemap.xml",
                $"{prefix}/robots.txt",
                $"{prefix}/rss.xml");

            return new DashboardSeoDto(
                _timeProvider.GetUtcNow(),
                links,
                site,
                postAudit,
                slugAudit,
                sitemap,
                ListLimit);
        }

        private static SeoIssuePostDto ToIssue(SeoPostAuditRow row) =>
            new(row.Id, row.Title, row.Slug, row.PublishedAt);

        private static SeoSlugIssueDto ToSlugIssue(Guid id, string name, string slug) =>
            new(id, name, slug);

        // ------------------------------------------------------------------ ops

        public async Task<DashboardOpsDto> GetOpsAsync(
            string? from, string? to, CancellationToken cancellationToken = default)
        {
            var range = ParseRange(from, to);

            return await _cache.GetOrCreateAsync(
                CacheKeys.AnalyticsOps(range.From, range.To, range.Timezone),
                token => BuildOpsAsync(range, token),
                CacheTtl,
                cacheNull: false,
                cancellationToken) ?? throw new InvalidOperationException("ops 聚合结果为空");
        }

        private async Task<DashboardOpsDto> BuildOpsAsync(AnalyticsDateRange range, CancellationToken ct)
        {
            var data = await _query.GetOpsAsync(range.FromUtc, range.ToUtc, ct);
            var bounds = await _analyticsQuery.GetDataBoundsAsync(range.FromUtc, range.ToUtc, ct);
            var bots = await _analyticsQuery.GetBotStatsAsync(range.FromUtc, range.ToUtc, ct);

            var dataSince = bounds.DataSince is null
                ? null
                : AnalyticsDateRange.Format(range.ToLocalDate(bounds.DataSince.Value));

            var pipeline = new PipelineHealthDto(
                data.TotalEventCount,
                data.EarliestEventAt,
                data.LatestEventAt,
                data.EventsInRange,
                bots,
                _options.RetentionDays,
                dataSince,
                bounds.HasData);

            var accounts = new OpsAccountsDto(
                data.AccountTotal,
                data.AccountActive,
                Math.Max(0, data.AccountTotal - data.AccountActive),
                data.AccountAdmins,
                data.AccountAuthors,
                data.LatestLoginAt);

            var authorLinks = new OpsAuthorLinksDto(
                data.AuthorCount,
                data.LinkedAuthorCount,
                Math.Max(0, data.AuthorCount - data.LinkedAuthorCount));

            return new DashboardOpsDto(
                range.ToDto(),
                range.Timezone,
                _timeProvider.GetUtcNow(),
                dataSince,
                bounds.HasData,
                pipeline,
                accounts,
                data.ExternalLogins,
                authorLinks,
                new OpsNotAvailableDto(false, false, false, false, Phase3));
        }
    }
}
