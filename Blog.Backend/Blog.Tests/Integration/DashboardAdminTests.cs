using System.Net;
using System.Xml.Linq;
using Blog.Application.Common;
using Blog.Application.Interfaces;
using Blog.Application.Services.Analytics;
using Blog.Application.Services.Dashboard;
using Blog.Domain.Entities;
using Blog.Infrastructure.Persistence;
using Blog.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Blog.Tests.Integration;

/// <summary>
/// 后台数据看板新增接口（content / seo / ops）集成测试：
/// AdminOnly 权限矩阵、参数校验、内容存量/发布节奏/异常列表聚合、站内 SEO 占位 slug 与 sitemap 统计、
/// 运维管道健康与 Phase 3 真实数据源（请求指标 / 安全事件 / 路由事件 / 审计日志）。
/// 测试库被整个集合共享：凡全局计数都使用「播种前基线 + 增量」断言；自有种子用唯一标题/Id 定位。
/// </summary>
[Collection(BlogApiCollection.Name)]
public sealed class DashboardAdminTests
{
    private readonly BlogApiFixture _fixture;
    private readonly ApiClient _api;
    private string? _adminToken;
    private string? _authorToken;

    public DashboardAdminTests(BlogApiFixture fixture)
    {
        _fixture = fixture;
        _api = new ApiClient(fixture.CreateClient());

        // 与 AnalyticsAdminTests 一致：固定区间 + Redis 随机 db 可能复用，先清 analytics 前缀避免跨运行污染
        fixture.Factory.Services
            .GetRequiredService<ICacheService>()
            .RemoveByPrefixAsync(CacheKeys.AnalyticsPrefix)
            .GetAwaiter().GetResult();
    }

    private async Task<string> AdminAsync() =>
        _adminToken ??= await _api.LoginAsync("admin@example.com", "Admin@12345");

    private async Task<string> AuthorAsync()
    {
        if (_authorToken is not null) return _authorToken;

        var admin = await AdminAsync();
        var email = $"dashboard-author-{Guid.NewGuid():N}@example.com";
        const string password = "Author@12345";
        var (status, code, _, message) = await _api.CallAsync<object>(
            HttpMethod.Post, "/api/users", admin,
            new { email, password, role = "Author", authorId = (Guid?)null });
        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok,
            $"创建作者失败 {status}/{code} {message}");

        _authorToken = await _api.LoginAsync(email, password);
        return _authorToken;
    }

    private async Task<T> GetOkAsync<T>(string path)
    {
        var (status, code, data, message) = await _api.CallAsync<T>(
            HttpMethod.Get, path, await AdminAsync());
        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok,
            $"GET {path} 应返回 200/0，实际 {status}/{code} {message}");
        Assert.NotNull(data);
        return data!;
    }

    private async Task ClearAnalyticsCacheAsync()
    {
        await _fixture.Factory.Services
            .GetRequiredService<ICacheService>()
            .RemoveByPrefixAsync(CacheKeys.AnalyticsPrefix);
    }

    // ------------------------------------------------------------------ 权限 / 参数

    [Fact]
    public async Task 看板新增接口_权限矩阵_匿名401_作者403_管理员200()
    {
        var endpoints = new[]
        {
            "/api/admin/analytics/content?from=2025-06-01&to=2025-06-02",
            "/api/admin/analytics/seo",
            "/api/admin/analytics/ops?from=2025-06-01&to=2025-06-02",
        };

        foreach (var endpoint in endpoints)
        {
            var anonymous = await _api.CallAsync<object>(HttpMethod.Get, endpoint);
            Assert.True(anonymous.Status == HttpStatusCode.Unauthorized && anonymous.Code == Codes.Unauthorized,
                $"匿名 {endpoint} 期望 401/4010，实际 {anonymous.Status}/{anonymous.Code}");

            var author = await AuthorAsync();
            var authorResult = await _api.CallAsync<object>(HttpMethod.Get, endpoint, author);
            Assert.True(authorResult.Status == HttpStatusCode.Forbidden && authorResult.Code == Codes.Forbidden,
                $"作者 {endpoint} 期望 403/4030，实际 {authorResult.Status}/{authorResult.Code}");

            var adminResult = await _api.CallAsync<object>(HttpMethod.Get, endpoint, await AdminAsync());
            Assert.True(adminResult.Status == HttpStatusCode.OK && adminResult.Code == Codes.Ok,
                $"管理员 {endpoint} 期望 200/0，实际 {adminResult.Status}/{adminResult.Code}");
        }
    }

    [Fact]
    public async Task 看板新增接口_非法日期与陈旧月数返回4001()
    {
        var admin = await AdminAsync();
        foreach (var path in new[]
                 {
                     "/api/admin/analytics/content?from=2025-06-02&to=2025-06-01",
                     "/api/admin/analytics/content?from=2025/06/01&to=2025-06-02",
                     "/api/admin/analytics/content?from=2024-01-01&to=2025-06-01",
                     "/api/admin/analytics/content?staleMonths=abc",
                     "/api/admin/analytics/content?staleMonths=0",
                     "/api/admin/analytics/content?staleMonths=121",
                     "/api/admin/analytics/ops?from=2025-06-02&to=2025-06-01",
                     "/api/admin/analytics/ops?from=not-a-date",
                 })
        {
            var (status, code, _, _) = await _api.CallAsync<object>(HttpMethod.Get, path, admin);
            Assert.True(status == HttpStatusCode.BadRequest && code == Codes.InvalidArgument,
                $"{path} 期望 400/4001，实际 {status}/{code}");
        }
    }

    // ------------------------------------------------------------------ 内容

    [Fact]
    public async Task 内容_存量KPI_发布节奏_分布_异常列表_旧口径标注()
    {
        var suffix = Guid.NewGuid().ToString("N")[..10];
        Guid p1Id, p2Id, p3Id, categoryId, usedTagId, unusedTagId, collectionId, authorId;
        string p1Title, categoryName, usedTagName, unusedTagName, collectionTitle, authorName;
        DateTimeOffset p2PublishedAt;

        int basePublished, baseDraft, baseCategories, baseTags, baseCollections, baseAuthors, baseUsers;
        long baseWords, baseViews;

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();

            // 基线（全局计数）——测试库被整个集合共享
            basePublished = await db.Posts.CountAsync(p => p.PublishedAt != null);
            baseDraft = await db.Posts.CountAsync(p => p.PublishedAt == null);
            baseWords = await db.Posts.Where(p => p.PublishedAt != null).SumAsync(p => (long)p.WordCount);
            baseViews = await db.Posts.Where(p => p.PublishedAt != null).SumAsync(p => (long)p.ViewCount);
            baseCategories = await db.Categories.CountAsync();
            baseTags = await db.Tags.CountAsync();
            baseCollections = await db.Collections.CountAsync();
            baseAuthors = await db.Authors.CountAsync();
            baseUsers = await db.Users.CountAsync();

            var category = new Category($"看板分类-{suffix}");
            category.UpdateSlug($"dash-cat-{suffix}");
            var usedTag = new Tag($"看板标签A-{suffix}");
            usedTag.UpdateSlug($"dash-tag-a-{suffix}");
            var unusedTag = new Tag($"看板标签B-{suffix}");
            unusedTag.UpdateSlug($"dash-tag-b-{suffix}");
            var collection = new Collection($"看板专栏-{suffix}", $"dash-col-{suffix}", "测试专栏", string.Empty, 1, true);
            // Author/User 构造函数不生成 Id（由仓储在 Add 时生成）；直接播种时显式指定，
            // 否则 Post.AuthorId 会绑定到空 Guid，触发 FK 约束失败。
            var author = new Author($"看板作者-{suffix}", $"dash-author-{suffix}@example.com", string.Empty, string.Empty)
            {
                Id = Guid.NewGuid(),
            };
            var user = new User($"dash-user-{suffix}@example.com", "test-hash", UserRole.Author, author.Id)
            {
                Id = Guid.NewGuid(),
            };

            p1Title = $"看板文章P1-{suffix}";
            var p1 = new Post(p1Title, new string('a', 100), "summary", author.Id, category.Id, string.Empty, publishNow: false);
            p1.UpdateSlug(SlugRules.Fallback(SlugRules.PostFallbackPrefix, p1.Id));
            p1.Publish();
            p1.Tags.Add(usedTag);

            var p2 = new Post($"看板文章P2-{suffix}", new string('b', 40), "summary", null, null, string.Empty, publishNow: true);
            p2.UpdateSlug(SlugRules.Fallback(SlugRules.PostFallbackPrefix, p2.Id));
            p2PublishedAt = p2.PublishedAt!.Value;

            var p3 = new Post($"看板草稿P3-{suffix}", new string('c', 30), "summary", author.Id, null, string.Empty, publishNow: false);
            p3.UpdateSlug(SlugRules.Fallback(SlugRules.PostFallbackPrefix, p3.Id));

            db.Categories.Add(category);
            db.Tags.AddRange(usedTag, unusedTag);
            db.Collections.Add(collection);
            db.Authors.Add(author);
            db.Users.Add(user);
            db.Posts.AddRange(p1, p2, p3);
            db.PostCollections.AddRange(
                new PostCollection { PostId = p1.Id, CollectionId = collection.Id },
                new PostCollection { PostId = p3.Id, CollectionId = collection.Id });
            await db.SaveChangesAsync();

            // P1：固定 2025-06-10（站点时区 10:00），历史累计浏览 500（旧口径）
            var fixedPublishedAt = new DateTimeOffset(2025, 6, 10, 2, 0, 0, TimeSpan.Zero);
            await db.Posts.Where(p => p.Id == p1.Id).ExecuteUpdateAsync(s => s
                .SetProperty(p => p.PublishedAt, fixedPublishedAt)
                .SetProperty(p => p.ViewCount, 500));

            p1Id = p1.Id;
            p2Id = p2.Id;
            p3Id = p3.Id;
            categoryId = category.Id;
            usedTagId = usedTag.Id;
            unusedTagId = unusedTag.Id;
            collectionId = collection.Id;
            authorId = author.Id;
            categoryName = category.Name;
            usedTagName = usedTag.Name;
            unusedTagName = unusedTag.Name;
            collectionTitle = collection.Title;
            authorName = author.Name;
        }

        await ClearAnalyticsCacheAsync();

        // 固定区间 2025-06-01..2025-06-30：站点时区自然月结束月为 2025-06
        var data = await GetOkAsync<DashboardContentResponse>(
            "/api/admin/analytics/content?from=2025-06-01&to=2025-06-30");

        // ---- 存量 KPI（增量断言）
        Assert.Equal(basePublished + 2, data.Stock.PublishedCount);
        Assert.Equal(baseDraft + 1, data.Stock.DraftCount);
        Assert.Equal(baseWords + 100 + 40, data.Stock.TotalWordCount);
        Assert.Equal(baseViews + 500, data.Stock.HistoricalViewTotal);
        Assert.Equal(baseCategories + 1, data.Stock.CategoryCount);
        Assert.Equal(baseTags + 2, data.Stock.TagCount);
        Assert.Equal(baseCollections + 1, data.Stock.CollectionCount);
        Assert.Equal(baseAuthors + 1, data.Stock.AuthorCount);
        Assert.Equal(baseUsers + 1, data.Stock.UserCount);
        Assert.True(data.Stock.AverageWordCount > 0);
        Assert.True(data.Stock.SiteDays > 0);
        Assert.Equal(1, data.Stock.PublishedInRange); // 仅 P1 落在 2025-06 区间（P2 是当前时间）
        Assert.Contains("旧口径", data.HistoricalViewsNote);
        Assert.Equal(50, data.ListLimit);
        Assert.Equal("Asia/Shanghai", data.Timezone);

        // ---- 发布节奏：固定 24 个月，截止 2025-06；2025-06 仅 P1
        Assert.Equal(24, data.MonthlyPublishing.Count);
        Assert.Equal("2023-07", data.MonthlyPublishing[0].Month);
        Assert.Equal("2025-06", data.MonthlyPublishing[^1].Month);
        Assert.Equal(1, data.MonthlyPublishing[^1].PublishedCount);
        for (var i = 1; i < data.MonthlyPublishing.Count; i++)
            Assert.Equal(1, MonthDiff(data.MonthlyPublishing[i - 1].Month, data.MonthlyPublishing[i].Month));

        // ---- 分布
        var cat = Assert.Single(data.Categories, c => c.Id == categoryId);
        Assert.Equal(categoryName, cat.Name);
        Assert.Equal(1, cat.PublishedPostCount);

        var used = Assert.Single(data.Tags, t => t.Id == usedTagId);
        Assert.Equal(usedTagName, used.Name);
        Assert.Equal(1, used.PublishedPostCount);

        var unused = Assert.Single(data.Tags, t => t.Id == unusedTagId);
        Assert.Equal(unusedTagName, unused.Name);
        Assert.Equal(0, unused.PublishedPostCount);
        Assert.Contains(data.UnusedTags, t => t.Id == unusedTagId);
        Assert.DoesNotContain(data.UnusedTags, t => t.Id == usedTagId);

        var col = Assert.Single(data.Collections, c => c.Id == collectionId);
        Assert.Equal(collectionTitle, col.Title);
        Assert.True(col.IsPublished);
        Assert.Equal(1, col.PublishedPostCount);
        Assert.Equal(1, col.DraftPostCount);
        Assert.NotNull(col.LastPostAt);

        var authorItem = Assert.Single(data.Authors, a => a.Id == authorId);
        Assert.Equal(authorName, authorItem.Name);
        Assert.Equal(1, authorItem.PublishedCount);
        Assert.Equal(1, authorItem.DraftCount);
        // 作者字数与内容存量口径一致：只统计已发布文章（P1=100；草稿 P3 不计）
        Assert.Equal(100, authorItem.TotalWordCount);
        Assert.NotNull(authorItem.LastPublishedAt);

        // ---- Top 文章（按历史累计浏览旧口径；P1=500）
        var topP1 = Assert.Single(data.TopPosts, p => p.Id == p1Id);
        Assert.Equal(500, topP1.HistoricalViewCount);
        Assert.Equal(categoryName, topP1.CategoryName);
        Assert.Contains(usedTagName, topP1.Tags);
        Assert.Equal(100, topP1.WordCount);
        for (var i = 1; i < data.TopPosts.Count; i++)
            Assert.True(data.TopPosts[i - 1].HistoricalViewCount >= data.TopPosts[i].HistoricalViewCount,
                "Top 文章应按历史累计浏览降序");

        // ---- 零浏览（旧口径）
        Assert.True(data.ZeroViewCount >= 1);
        var zeroP2 = Assert.Single(data.ZeroViewPosts, p => p.Id == p2Id);
        Assert.Equal(0, zeroP2.HistoricalViewCount);
        Assert.Equal(40, zeroP2.WordCount);

        // ---- 陈旧内容：P1（2025-06）相对当前（2026-12）超过默认 12 个月
        Assert.True(data.StaleCount >= 1);
        Assert.Equal(12, data.StaleMonths);
        var staleP1 = Assert.Single(data.StalePosts, p => p.Id == p1Id);
        Assert.True(staleP1.DaysSinceUpdate > 300, $"P1 应超过 300 天未更新，实际 {staleP1.DaysSinceUpdate}");
        Assert.Equal(500, staleP1.HistoricalViewCount);
        Assert.Null(staleP1.UpdatedAt);

        // ---- 草稿年龄
        var draftP3 = Assert.Single(data.Drafts, d => d.Id == p3Id);
        Assert.True(draftP3.AgeDays >= 0);
        Assert.Equal(30, draftP3.WordCount);
        Assert.Null(draftP3.UpdatedAt);

        // ---- staleMonths=120：阈值放宽到 10 年，不再有陈旧内容
        await ClearAnalyticsCacheAsync();
        var relaxed = await GetOkAsync<DashboardContentResponse>(
            "/api/admin/analytics/content?from=2025-06-01&to=2025-06-30&staleMonths=120");
        Assert.Equal(120, relaxed.StaleMonths);
        Assert.Equal(0, relaxed.StaleCount);
        Assert.Empty(relaxed.StalePosts);

        // ---- 默认区间（最近 30 天）：P2 在当前月发布节奏与区间发布数中
        await ClearAnalyticsCacheAsync();
        var current = await GetOkAsync<DashboardContentResponse>("/api/admin/analytics/content");
        var p2Local = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(p2PublishedAt,
            TimeZoneInfo.FindSystemTimeZoneById("Asia/Shanghai")).DateTime);
        var expectedMonth = p2Local.ToString("yyyy-MM");
        Assert.Equal(expectedMonth, current.MonthlyPublishing[^1].Month);
        Assert.True(current.MonthlyPublishing[^1].PublishedCount >= 1);
        Assert.True(current.Stock.PublishedInRange >= 1);
        Assert.Contains(current.ZeroViewPosts, p => p.Id == p2Id);

        static int MonthDiff(string previous, string next)
        {
            var a = DateOnly.Parse(previous + "-01");
            var b = DateOnly.Parse(next + "-01");
            return (b.Year - a.Year) * 12 + b.Month - a.Month;
        }
    }

    // ------------------------------------------------------------------ 站内 SEO

    [Fact]
    public async Task Seo_占位slug_站点配置_sitemap统计与链接_路由事件_无GSC()
    {
        var admin = await AdminAsync();
        var suffix = Guid.NewGuid().ToString("N")[..10];

        var before = await AnalyticsTestSupport.WithDbAsync(_fixture, async db => new
        {
            Published = await db.Posts.CountAsync(p => p.PublishedAt != null),
            PublishedSlugs = await db.Posts.Where(p => p.PublishedAt != null)
                .Select(p => p.Slug).ToListAsync(),
            CategorySlugs = await db.Categories.Select(c => c.Slug).ToListAsync(),
            TagSlugs = await db.Tags.Select(t => t.Slug).ToListAsync(),
        });
        var beforeFallbackPosts = before.PublishedSlugs
            .Count(s => SlugRules.IsFallback(s, SlugRules.PostFallbackPrefix));
        var beforeFallbackCategories = before.CategorySlugs
            .Count(s => SlugRules.IsFallback(s, SlugRules.CategoryFallbackPrefix));
        var beforeFallbackTags = before.TagSlugs
            .Count(s => SlugRules.IsFallback(s, SlugRules.TagFallbackPrefix));

        // 站点级 SEO 配置：全部填写
        await SeoTestSupport.PutSiteConfigAsync(_api, admin, "SiteDescription", $"看板SEO站点描述-{suffix}");
        await SeoTestSupport.PutSiteConfigAsync(_api, admin, "SiteDefaultOgImage", SeoTestSupport.GoodOgImageUrl);
        await SeoTestSupport.PutSiteConfigAsync(_api, admin, "SiteVerificationGoogle", $"google-{suffix}");
        await SeoTestSupport.PutSiteConfigAsync(_api, admin, "SiteVerificationBing", $"bing-{suffix}");
        await SeoTestSupport.PutSiteConfigAsync(_api, admin, "SiteVerificationBaidu", $"baidu-{suffix}");

        var filled = await SeoTestSupport.CreatePostAsync(
            _api, admin, publish: true, slug: $"dash-seo-filled-{suffix}");
        await SeoTestSupport.CreatePostAsync(
            _api, admin, publish: false, slug: $"dash-seo-draft-{suffix}");
        var category = await SeoTestSupport.CreateCategoryAsync(_api, admin, slug: $"dash-seo-cat-{suffix}");
        var tag = await SeoTestSupport.CreateTagAsync(_api, admin, slug: $"dash-seo-tag-{suffix}");

        // 占位 slug 口径：
        // 1) 创建时不传 slug → 确定性 fallback（post-{Id前12位hex}）
        var fallbackPost = await SeoTestSupport.CreatePostAsync(
            _api, admin, publish: true, slug: null);
        // 2) 带数字唯一化后缀（-2）的占位 slug 仍算占位
        var fallbackSuffixSlug = $"post-{Guid.NewGuid():N}"[..17] + "-2";
        var fallbackSuffixPost = await SeoTestSupport.CreatePostAsync(
            _api, admin, publish: true, slug: fallbackSuffixSlug);
        // 3) 同前缀但 12 位 hex 之后不是数字后缀 → 人工 slug，不算占位
        var fakeFallbackSlug = $"post-{Guid.NewGuid():N}"[..17] + "x";
        var fakeFallbackPost = await SeoTestSupport.CreatePostAsync(
            _api, admin, publish: true, slug: fakeFallbackSlug);
        // 4) 草稿即使仍是占位 slug 也不计入 SEO 审计
        var fallbackDraft = await SeoTestSupport.CreatePostAsync(
            _api, admin, publish: false, slug: null);
        // 5) 分类/标签不传 slug → 生成 category-/tag- 占位 slug；人工 category-/tag- 前缀不算占位
        var fallbackCategory = await SeoTestSupport.CreateCategoryAsync(
            _api, admin, name: $"0000占位分类-{suffix}");
        var manualCategory = await SeoTestSupport.CreateCategoryAsync(
            _api, admin, name: $"手动分类-{suffix}", slug: $"category-guide-{suffix}");
        var fallbackTag = await SeoTestSupport.CreateTagAsync(
            _api, admin, name: $"0000占位标签-{suffix}");
        var manualTag = await SeoTestSupport.CreateTagAsync(
            _api, admin, name: $"手动标签-{suffix}", slug: $"tag-guide-{suffix}");

        var after = await AnalyticsTestSupport.WithDbAsync(_fixture, async db => new
        {
            Published = await db.Posts.CountAsync(p => p.PublishedAt != null),
            Categories = await db.Categories.CountAsync(),
            Tags = await db.Tags.CountAsync(),
            Collections = await db.Collections.CountAsync(),
        });

        // SEO 服务自身有 10 分钟缓存；清掉 analytics/seo 前缀确保读取当前库
        var cache = _fixture.Factory.Services.GetRequiredService<ICacheService>();
        await cache.RemoveByPrefixAsync(CacheKeys.AnalyticsPrefix);
        await cache.RemoveByPrefixAsync(CacheKeys.SeoPrefix);

        var data = await GetOkAsync<DashboardSeoResponse>("/api/admin/analytics/seo");

        // ---- 文章 slug 审计（增量：只新增了 2 篇占位 slug；草稿不计）
        Assert.Equal(after.Published, data.Posts.PublishedCount);
        Assert.Equal(beforeFallbackPosts + 2, data.Posts.FallbackSlugCount);
        Assert.Equal(
            Math.Min(beforeFallbackPosts + 2, data.ListLimit),
            data.Posts.FallbackSlug.Count);
        Assert.Equal(50, data.ListLimit);

        // 新发布的占位 slug 文章在列表里；草稿、同前缀人工 slug、已填 slug 文章都不在
        Assert.Contains(data.Posts.FallbackSlug, p => p.Id == fallbackPost.Id);
        Assert.Contains(data.Posts.FallbackSlug, p => p.Id == fallbackSuffixPost.Id);
        Assert.DoesNotContain(data.Posts.FallbackSlug, p => p.Id == fakeFallbackPost.Id);
        Assert.DoesNotContain(data.Posts.FallbackSlug, p => p.Id == fallbackDraft.Id);
        Assert.DoesNotContain(data.Posts.FallbackSlug, p => p.Id == filled.Id);

        // ---- 分类/标签占位 slug；专栏仍为缺 slug 口径（数据库 NOT NULL，正常为 0）
        Assert.Equal(after.Categories, data.Taxonomies.CategoryCount);
        Assert.Equal(after.Tags, data.Taxonomies.TagCount);
        Assert.Equal(after.Collections, data.Taxonomies.CollectionCount);
        Assert.Equal(beforeFallbackCategories + 1, data.Taxonomies.CategoriesFallbackSlug);
        Assert.Equal(beforeFallbackTags + 1, data.Taxonomies.TagsFallbackSlug);
        Assert.Equal(0, data.Taxonomies.CollectionsMissingSlug);
        Assert.Equal(
            Math.Min(beforeFallbackCategories + 1, data.ListLimit),
            data.Taxonomies.CategoriesFallbackSlugList.Count);
        Assert.Equal(
            Math.Min(beforeFallbackTags + 1, data.ListLimit),
            data.Taxonomies.TagsFallbackSlugList.Count);
        Assert.Contains(data.Taxonomies.CategoriesFallbackSlugList, c => c.Id == fallbackCategory.Id);
        Assert.DoesNotContain(data.Taxonomies.CategoriesFallbackSlugList, c => c.Id == manualCategory.Id);
        Assert.DoesNotContain(data.Taxonomies.CategoriesFallbackSlugList, c => c.Id == category.Id);
        Assert.Contains(data.Taxonomies.TagsFallbackSlugList, t => t.Id == fallbackTag.Id);
        Assert.DoesNotContain(data.Taxonomies.TagsFallbackSlugList, t => t.Id == manualTag.Id);
        Assert.DoesNotContain(data.Taxonomies.TagsFallbackSlugList, t => t.Id == tag.Id);
        Assert.Empty(data.Taxonomies.CollectionsMissingSlugList);
        Assert.True(SlugRules.IsFallback(fallbackCategory.Slug, SlugRules.CategoryFallbackPrefix));
        Assert.True(SlugRules.IsFallback(fallbackTag.Slug, SlugRules.TagFallbackPrefix));
        Assert.NotEqual(Guid.Empty, category.Id);
        Assert.False(string.IsNullOrWhiteSpace(category.Slug));
        Assert.NotEqual(Guid.Empty, tag.Id);
        Assert.False(string.IsNullOrWhiteSpace(tag.Slug));

        // ---- 站点级配置
        Assert.True(data.Site.SiteDescriptionConfigured);
        Assert.True(data.Site.DefaultOgImageConfigured);
        Assert.True(data.Site.VerificationGoogleConfigured);
        Assert.True(data.Site.VerificationBingConfigured);
        Assert.True(data.Site.VerificationBaiduConfigured);
        Assert.False(string.IsNullOrWhiteSpace(data.Site.SiteName));

        // ---- 链接与 sitemap 统计（与公开 /sitemap.xml 完全一致）
        var baseUrl = _fixture.Factory.Services.GetRequiredService<IOptions<SiteOptions>>().Value.BaseUrl;
        Assert.Equal(baseUrl, data.Links.SiteBaseUrl);
        Assert.Equal($"{baseUrl}/sitemap.xml", data.Links.Sitemap);
        Assert.Equal($"{baseUrl}/robots.txt", data.Links.Robots);
        Assert.Equal($"{baseUrl}/rss.xml", data.Links.Rss);

        using var client = _fixture.CreateClient();
        var sitemapResponse = await client.GetAsync("/sitemap.xml");
        var xml = await sitemapResponse.Content.ReadAsStringAsync();
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var locCount = XDocument.Parse(xml).Root!.Descendants(ns + "loc").Count();

        Assert.Equal(locCount, data.Sitemap.UrlCount);
        Assert.Equal(6, data.Sitemap.StaticPageCount);
        Assert.Equal(
            data.Sitemap.StaticPageCount + data.Sitemap.CollectionUrlCount + data.Sitemap.CategoryUrlCount
            + data.Sitemap.TagUrlCount + data.Sitemap.PostUrlCount,
            data.Sitemap.UrlCount);
        Assert.True(data.Sitemap.PostUrlCount >= 2);
        Assert.NotNull(data.Sitemap.LastModified);

        // ---- SSR 路由事件：计数口径一致，保留期来自配置
        var seoOptions = AnalyticsTestSupport.GetOptions(_fixture);
        Assert.Equal(seoOptions.SeoRouteEventsRetentionDays, data.SeoRouteEvents.RetentionDays);
        Assert.Equal(
            data.SeoRouteEvents.Redirect301Count + data.SeoRouteEvents.NotFound404Count
            + data.SeoRouteEvents.Gone410Count,
            data.SeoRouteEvents.TotalEvents);
        Assert.True(data.SeoRouteEvents.RecentEvents.Count <= 50);

        var json = System.Text.Json.JsonSerializer.Serialize(data);
        Assert.False(json.Contains("searchConsole", StringComparison.OrdinalIgnoreCase));
        Assert.False(json.Contains("gsc", StringComparison.OrdinalIgnoreCase));
        Assert.False(json.Contains("missingSeoTitle", StringComparison.OrdinalIgnoreCase));
        Assert.False(json.Contains("missingMetaDescription", StringComparison.OrdinalIgnoreCase));
        Assert.False(json.Contains("missingOgImage", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Seo_占位slug计数全量_列表最多ListLimit条_排除软删与草稿()
    {
        var admin = await AdminAsync();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var seededIds = new List<Guid>();

        var before = await AnalyticsTestSupport.WithDbAsync(_fixture, async db => new
        {
            Fallback = (await db.Posts.Where(p => p.PublishedAt != null)
                    .Select(p => p.Slug).ToListAsync())
                .Count(s => SlugRules.IsFallback(s, SlugRules.PostFallbackPrefix)),
        });

        try
        {
            using (var scope = _fixture.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
                for (var i = 0; i < DashboardService.ListLimit + 1; i++)
                {
                    var post = new Post($"看板占位边界-{suffix}-{i}", "正文", "摘要", null, null, string.Empty,
                        publishNow: true);
                    post.UpdateSlug(SlugRules.Fallback(SlugRules.PostFallbackPrefix, post.Id));
                    db.Posts.Add(post);
                    seededIds.Add(post.Id);
                }

                // 软删的占位 slug 文章不计入（全局查询过滤器排除）
                var deleted = new Post($"看板占位软删-{suffix}", "正文", "摘要", null, null, string.Empty,
                    publishNow: true);
                deleted.UpdateSlug(SlugRules.Fallback(SlugRules.PostFallbackPrefix, deleted.Id));
                db.Posts.Add(deleted);
                await db.SaveChangesAsync();
                seededIds.Add(deleted.Id);
                await db.Posts.Where(p => p.Id == deleted.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.IsDeleted, true));
            }

            await ClearAnalyticsCacheAsync();
            var data = await GetOkAsync<DashboardSeoResponse>("/api/admin/analytics/seo");

            Assert.Equal(50, data.ListLimit);
            Assert.Equal(before.Fallback + DashboardService.ListLimit + 1, data.Posts.FallbackSlugCount);
            Assert.Equal(data.ListLimit, data.Posts.FallbackSlug.Count);
            Assert.All(data.Posts.FallbackSlug, p =>
            {
                Assert.True(SlugRules.IsFallback(p.Slug, SlugRules.PostFallbackPrefix));
                Assert.Contains(p.Id, seededIds);
            });
            Assert.DoesNotContain(data.Posts.FallbackSlug, p => p.Id == seededIds[^1]);
        }
        finally
        {
            // 清理种子，避免影响其他测试的列表/计数
            using var scope = _fixture.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
            await db.Posts.IgnoreQueryFilters()
                .Where(p => seededIds.Contains(p.Id))
                .ExecuteDeleteAsync();
            await ClearAnalyticsCacheAsync();
        }
    }

    // ------------------------------------------------------------------ 运维与安全

    [Fact]
    public async Task Ops_采集管道健康_账号概览_Phase3已接入_真实数据源()
    {
        var humanVisitor = Guid.NewGuid();
        var botVisitor = Guid.NewGuid();

        // 固定 2022-02-02（其他测试未使用的日期），避免与共享事件表互相污染
        await AnalyticsTestSupport.SeedAsync(_fixture,
            AnalyticsTestSupport.MakeEvent(
                AnalyticsEventTypes.PageView, AnalyticsTestSupport.Local(2022, 2, 2, 10),
                visitorId: humanVisitor, viewId: Guid.NewGuid(), targetType: "post", path: "/post/ops-test"),
            AnalyticsTestSupport.MakeEvent(
                AnalyticsEventTypes.PageView, AnalyticsTestSupport.Local(2022, 2, 2, 11),
                visitorId: botVisitor, viewId: Guid.NewGuid(), targetType: "post", path: "/post/ops-test",
                isBot: true));

        await ClearAnalyticsCacheAsync();
        var data = await GetOkAsync<DashboardOpsResponse>(
            "/api/admin/analytics/ops?from=2022-02-02&to=2022-02-02");

        Assert.True(data.HasData);
        Assert.NotNull(data.DataSince);
        Assert.Equal(2, data.Pipeline.EventsInRange);
        Assert.Equal(1, data.Pipeline.Bots.BotPageViews);
        Assert.Equal(1, data.Pipeline.Bots.HumanPageViews);
        Assert.Equal(0.5, data.Pipeline.Bots.BotRatio!.Value, 3);
        Assert.True(data.Pipeline.TotalEventCount >= 2);
        Assert.NotNull(data.Pipeline.EarliestEventAt);
        Assert.NotNull(data.Pipeline.LatestEventAt);
        Assert.Equal(AnalyticsTestSupport.GetOptions(_fixture).RetentionDays, data.Pipeline.RetentionDays);
        Assert.True(data.Pipeline.EventsInRange > 0);

        // 账号侧：汇总现有 Users/Authors/ExternalLogins
        Assert.True(data.Accounts.Total >= 1);
        Assert.True(data.Accounts.Active >= 1);
        Assert.True(data.Accounts.Admins >= 1);
        Assert.Equal(Math.Max(0, data.Accounts.Total - data.Accounts.Active), data.Accounts.Disabled);
        Assert.True(data.AuthorLinks.AuthorCount >= data.AuthorLinks.LinkedAuthorCount);
        Assert.NotNull(data.ExternalLogins);

        var options = AnalyticsTestSupport.GetOptions(_fixture);

        // Phase 3 四类数据源均已接入，不再有 NotAvailable 占位
        Assert.True(data.Sources.RequestMetrics);
        Assert.True(data.Sources.SecurityEvents);
        Assert.True(data.Sources.SeoRouteEvents);
        Assert.True(data.Sources.AuditLogs);
        Assert.Equal("Phase 3 已接入", data.Sources.Phase);

        // 各数据源保留期与配置一致，汇总字段与明细口径一致
        Assert.Equal(options.RequestMetricsRetentionDays, data.RequestMetrics.RetentionDays);
        Assert.Equal(options.SecurityEventsRetentionDays, data.SecurityEvents.RetentionDays);
        Assert.Equal(options.SeoRouteEventsRetentionDays, data.SeoRouteEvents.RetentionDays);
        Assert.Equal(options.AuditLogRetentionDays, data.AuditLogs.RetentionDays);
        Assert.Equal(
            data.RequestMetrics.TotalRequests,
            data.RequestMetrics.Trend.Sum(t => t.Requests));
        Assert.True(data.SecurityEvents.TotalEvents >=
            data.SecurityEvents.LoginFailedCount + data.SecurityEvents.RateLimitedCount);
        Assert.Equal(
            data.SeoRouteEvents.Redirect301Count + data.SeoRouteEvents.NotFound404Count
            + data.SeoRouteEvents.Gone410Count,
            data.SeoRouteEvents.TotalEvents);
        Assert.NotNull(data.AuditLogs.RecentEvents);

        // 空区间：不伪造 0 趋势/机器人占比
        var empty = await GetOkAsync<DashboardOpsResponse>(
            "/api/admin/analytics/ops?from=2019-01-01&to=2019-01-02");
        Assert.False(empty.HasData);
        // dataSince 是「全表最早事件日」，与区间是否有数据无关（与其它聚合接口契约一致）
        Assert.NotNull(empty.DataSince);
        Assert.NotNull(empty.Pipeline.DataSince);
        Assert.False(empty.Pipeline.HasData);
        Assert.Equal(0, empty.Pipeline.EventsInRange);
        Assert.Equal(0, empty.Pipeline.Bots.BotPageViews);
        Assert.Equal(0, empty.Pipeline.Bots.HumanPageViews);
        Assert.Null(empty.Pipeline.Bots.BotRatio);
        // Phase 3 数据源仍为已接入；区间内没有事件时返回空集而不是伪造数据
        Assert.True(empty.Sources.RequestMetrics);
        Assert.Equal(0, empty.RequestMetrics.TotalRequests);
        Assert.Empty(empty.RequestMetrics.Trend);
        Assert.Equal(0, empty.SecurityEvents.TotalEvents);
        Assert.Empty(empty.SecurityEvents.RecentEvents);
        Assert.Equal(0, empty.SeoRouteEvents.TotalEvents);
        Assert.Empty(empty.SeoRouteEvents.RecentEvents);
        Assert.Equal(0, empty.AuditLogs.TotalEvents);
        Assert.Empty(empty.AuditLogs.RecentEvents);
    }
}

// ---- 看板接口响应模型（只声明测试用到的字段，避免与后端 DTO 强耦合）----

public sealed record ContentStockResponse(
    int PublishedCount,
    int DraftCount,
    long TotalWordCount,
    int AverageWordCount,
    int SiteDays,
    int CategoryCount,
    int TagCount,
    int CollectionCount,
    int AuthorCount,
    int UserCount,
    int ActiveUserCount,
    int AdminUserCount,
    int AuthorUserCount,
    long HistoricalViewTotal,
    int PublishedInRange);

public sealed record MonthlyPublishingResponse(string Month, int PublishedCount);

public sealed record TaxonomyResponse(Guid Id, string Name, string Slug, int PublishedPostCount);

public sealed record CollectionResponse(
    Guid Id,
    string Title,
    string Slug,
    bool IsPublished,
    int SortOrder,
    int PublishedPostCount,
    int DraftPostCount,
    DateTimeOffset? LastPostAt);

public sealed record AuthorResponse(
    Guid Id,
    string Name,
    int PublishedCount,
    int DraftCount,
    long TotalWordCount,
    DateTimeOffset? LastPublishedAt);

public sealed record TopPostResponse(
    Guid Id,
    string Title,
    string Slug,
    string? CategoryName,
    List<string> Tags,
    int HistoricalViewCount,
    int WordCount,
    DateTimeOffset? PublishedAt);

public sealed record PostListItemResponse(
    Guid Id,
    string Title,
    string Slug,
    string? CategoryName,
    int HistoricalViewCount,
    int WordCount,
    DateTimeOffset? PublishedAt);

public sealed record StalePostResponse(
    Guid Id,
    string Title,
    string Slug,
    string? CategoryName,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? UpdatedAt,
    DateTimeOffset LastActivityAt,
    int DaysSinceUpdate,
    int HistoricalViewCount);

public sealed record DraftItemResponse(
    Guid Id,
    string Title,
    string Slug,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    DateTimeOffset LastActivityAt,
    int AgeDays,
    int WordCount);

public sealed record UnusedTagResponse(Guid Id, string Name, string Slug);

public sealed record DashboardContentResponse(
    string Timezone,
    ContentStockResponse Stock,
    List<MonthlyPublishingResponse> MonthlyPublishing,
    List<TaxonomyResponse> Categories,
    List<TaxonomyResponse> Tags,
    List<CollectionResponse> Collections,
    List<AuthorResponse> Authors,
    List<TopPostResponse> TopPosts,
    int ZeroViewCount,
    List<PostListItemResponse> ZeroViewPosts,
    int StaleCount,
    int StaleMonths,
    List<StalePostResponse> StalePosts,
    List<DraftItemResponse> Drafts,
    List<UnusedTagResponse> UnusedTags,
    int ListLimit,
    string HistoricalViewsNote);

public sealed record SeoIssuePostResponse(Guid Id, string Title, string Slug, DateTimeOffset? PublishedAt);

public sealed record SeoSlugIssueResponse(Guid Id, string Name, string Slug);

public sealed record SeoPostAuditResponse(
    int PublishedCount,
    int FallbackSlugCount,
    List<SeoIssuePostResponse> FallbackSlug);

public sealed record SeoSlugAuditResponse(
    int CategoryCount,
    int CategoriesFallbackSlug,
    List<SeoSlugIssueResponse> CategoriesFallbackSlugList,
    int TagCount,
    int TagsFallbackSlug,
    List<SeoSlugIssueResponse> TagsFallbackSlugList,
    int CollectionCount,
    int CollectionsMissingSlug,
    List<SeoSlugIssueResponse> CollectionsMissingSlugList);

public sealed record SeoSiteSettingsResponse(
    string SiteName,
    bool SiteDescriptionConfigured,
    bool DefaultOgImageConfigured,
    bool VerificationGoogleConfigured,
    bool VerificationBingConfigured,
    bool VerificationBaiduConfigured);

public sealed record SitemapResponse(
    int UrlCount,
    int StaticPageCount,
    int CollectionUrlCount,
    int CategoryUrlCount,
    int TagUrlCount,
    int PostUrlCount,
    DateTimeOffset? LastModified);

public sealed record SeoLinksResponse(string? SiteBaseUrl, string Sitemap, string Robots, string Rss);

public sealed record SeoRouteEventResponse(
    long Id,
    DateTimeOffset OccurredAt,
    string Path,
    int Status,
    string? RedirectTo,
    string Source,
    bool? IsBot);

public sealed record SeoRouteEventsResponse(
    int TotalEvents,
    int Redirect301Count,
    int NotFound404Count,
    int Gone410Count,
    List<SeoRouteEventResponse> RecentEvents,
    int RetentionDays);

public sealed record DashboardSeoResponse(
    DateTimeOffset GeneratedAt,
    SeoLinksResponse Links,
    SeoSiteSettingsResponse Site,
    SeoPostAuditResponse Posts,
    SeoSlugAuditResponse Taxonomies,
    SitemapResponse Sitemap,
    SeoRouteEventsResponse SeoRouteEvents,
    int ListLimit);

public sealed record BotsResponse(int BotPageViews, int HumanPageViews, double? BotRatio);

public sealed record PipelineResponse(
    long TotalEventCount,
    DateTimeOffset? EarliestEventAt,
    DateTimeOffset? LatestEventAt,
    int EventsInRange,
    BotsResponse Bots,
    int RetentionDays,
    string? DataSince,
    bool HasData);

public sealed record AccountsResponse(
    int Total,
    int Active,
    int Disabled,
    int Admins,
    int Authors,
    DateTimeOffset? LatestLoginAt);

public sealed record ExternalLoginResponse(string Provider, int BindingCount, DateTimeOffset? LastLoginAt);

public sealed record AuthorLinksResponse(int AuthorCount, int LinkedAuthorCount, int AuthorsWithoutAccount);

public sealed record OpsSourcesResponse(bool RequestMetrics, bool SecurityEvents, bool SeoRouteEvents, bool AuditLogs, string Phase);

public sealed record OpsRequestTrendResponse(
    string Date,
    int Requests,
    int ClientErrors,
    int ServerErrors,
    int RateLimited);

public sealed record OpsRequestRouteResponse(
    string Source,
    string Route,
    string Method,
    int Requests,
    int ClientErrors,
    int ServerErrors,
    int RateLimited,
    double AverageDurationMs,
    int MaxDurationMs);

public sealed record OpsRequestMetricsResponse(
    int TotalRequests,
    int ClientErrors,
    int ServerErrors,
    int RateLimited,
    double AverageDurationMs,
    int MaxDurationMs,
    List<OpsRequestTrendResponse> Trend,
    List<OpsRequestRouteResponse> TopRoutes,
    List<OpsRequestRouteResponse> SlowRoutes,
    int RetentionDays);

public sealed record OpsSecurityEventResponse(
    long Id,
    DateTimeOffset OccurredAt,
    string EventType,
    Guid? AccountId,
    string? IpAddress,
    string? Detail);

public sealed record OpsSecurityIpResponse(
    string IpAddress,
    int EventCount,
    DateTimeOffset LastSeenAt,
    string? LastEventType);

public sealed record OpsSecurityEventsResponse(
    int TotalEvents,
    int LoginFailedCount,
    int RateLimitedCount,
    List<OpsSecurityIpResponse> TopIps,
    List<OpsSecurityEventResponse> RecentEvents,
    int RetentionDays);

public sealed record OpsAuditLogResponse(
    long Id,
    DateTimeOffset OccurredAt,
    Guid? ActorUserId,
    string? ActorEmail,
    string Action,
    string TargetType,
    string? TargetId,
    string Summary);

public sealed record OpsAuditLogsResponse(
    int TotalEvents,
    List<OpsAuditLogResponse> RecentEvents,
    int RetentionDays);

public sealed record DashboardOpsResponse(
    string Timezone,
    DateTimeOffset GeneratedAt,
    string? DataSince,
    bool HasData,
    PipelineResponse Pipeline,
    AccountsResponse Accounts,
    List<ExternalLoginResponse> ExternalLogins,
    AuthorLinksResponse AuthorLinks,
    OpsRequestMetricsResponse RequestMetrics,
    OpsSecurityEventsResponse SecurityEvents,
    SeoRouteEventsResponse SeoRouteEvents,
    OpsAuditLogsResponse AuditLogs,
    OpsSourcesResponse Sources);
