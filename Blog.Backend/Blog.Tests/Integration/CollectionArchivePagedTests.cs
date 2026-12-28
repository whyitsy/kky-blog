using System.Net;
using Blog.Application.Interfaces;
using Blog.Infrastructure.Persistence;
using Blog.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.Tests.Integration;

/// <summary>
/// 专栏与归档分页接口集成测试（公开只读）：
/// <list type="bullet">
///   <item><c>GET /api/collections/paged</c>：只含已发布专栏，排序/分页/PostCount/参数归一化；</item>
///   <item><c>GET /api/collections/{slug}/paged</c>：元数据完整、只含已发布文章、按专栏内排序、
///         未发布专栏对非管理员表现为 404、管理员可看元数据但文章仍只含已发布；</item>
///   <item><c>GET /api/posts/archives/paged</c>：按月份组分页，分页拼接后与现有全量归档完全一致
///         （组顺序、组内顺序、条目字段），只统计已发布文章，参数默认/上限/越界安全。</item>
/// </list>
///
/// <para><b>数据隔离</b>：测试库由整个集合共享，因此每个用例都新建唯一 slug / GUID，
/// 并尽量以「新旧接口在同一数据集上对比」的方式断言；归档用例直接播种精确 PublishedAt
/// 后会在 finally 中硬删除并清掉文章缓存，避免污染后续用例。</para>
/// </summary>
[Collection(BlogApiCollection.Name)]
public sealed class CollectionArchivePagedTests
{
    private readonly BlogApiFixture _fixture;
    private readonly ApiClient _api;
    private string? _adminToken;

    public CollectionArchivePagedTests(BlogApiFixture fixture)
    {
        _fixture = fixture;
        _api = new ApiClient(fixture.CreateClient());
    }

    private async Task<string> AdminAsync() =>
        _adminToken ??= await _api.LoginAsync("admin@example.com", "Admin@12345");

    // ================================================================ 专栏列表分页

    [Fact]
    public async Task 专栏列表分页_只含已发布_与现有列表一致_排序分页无重复无遗漏且PostCount正确()
    {
        var admin = await AdminAsync();
        var suffix = Guid.NewGuid().ToString("N")[..10];

        // 共享测试库中有用例直接写库播种且不清专栏缓存；先清缓存，保证新旧接口读到同一数据集
        await InvalidatePublicCachesAsync();

        // 负数 SortOrder 让新专栏排在种子数据之前；first(-50002) 应排在 second(-50001) 之前
        var first = await CreateCollectionAsync(admin, $"col-paged-first-{suffix}", isPublished: true, sortOrder: -50002);
        var second = await CreateCollectionAsync(admin, $"col-paged-second-{suffix}", isPublished: true, sortOrder: -50001);
        var hidden = await CreateCollectionAsync(admin, $"col-paged-hidden-{suffix}", isPublished: false, sortOrder: -50003);

        // second 关联 2 篇已发布 + 1 篇草稿；PostCount 只应统计已发布
        var published1 = await CreatePostAsync(admin, publish: true);
        var published2 = await CreatePostAsync(admin, publish: true);
        var draft = await CreatePostAsync(admin, publish: false);
        await SetPostsAsync(admin, second.Id, second.Version, [draft.Id, published2.Id, published1.Id]);

        // 旧接口行为保留：前台默认列表不含未发布；管理员 includeUnpublished=true 仍能读到未发布专栏
        var fullResp = await _api.CallAsync<List<PagedCollectionItem>>(HttpMethod.Get, "/api/collections");
        Assert.True(fullResp.Status == HttpStatusCode.OK && fullResp.Code == Codes.Ok && fullResp.Data is not null,
            $"读取现有专栏列表失败 {fullResp.Status}/{fullResp.Code} {fullResp.Message}");
        var full = fullResp.Data!;
        Assert.DoesNotContain(full, c => c.Id == hidden.Id);

        var adminAll = await _api.CallAsync<List<PagedCollectionItem>>(
            HttpMethod.Get, "/api/collections?includeUnpublished=true", admin);
        Assert.True(adminAll.Status == HttpStatusCode.OK && adminAll.Code == Codes.Ok && adminAll.Data is not null,
            $"管理员读取含未发布专栏列表失败 {adminAll.Status}/{adminAll.Code} {adminAll.Message}");
        Assert.Contains(adminAll.Data!, c => c.Id == hidden.Id);

        // 分页遍历所有已发布专栏（pageSize=2，覆盖多页）
        var paged = new List<PagedCollectionItem>();
        var page = 1;
        while (true)
        {
            var (status, code, data, message) = await _api.CallAsync<PagedPage<PagedCollectionItem>>(
                HttpMethod.Get, $"/api/collections/paged?page={page}&pageSize=2");
            Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
                $"专栏列表分页失败 page={page} {status}/{code} {message}");

            Assert.Equal(page, data!.Page);
            Assert.Equal(2, data.PageSize);
            Assert.Equal(full.Count, data.Total);
            Assert.Equal((int)Math.Ceiling(full.Count / 2.0), data.TotalPages);

            paged.AddRange(data.Items);
            if (paged.Count >= full.Count) break;
            page++;
        }

        // 与现有列表完全一致（顺序、无重复、无遗漏）
        Assert.Equal(full.Select(c => c.Id), paged.Select(c => c.Id));
        Assert.Equal(paged.Count, paged.Select(c => c.Id).Distinct().Count());

        // 未发布专栏绝不出现在公开分页中；管理员调用分页同样不返回未发布专栏
        Assert.DoesNotContain(paged, c => c.Id == hidden.Id);
        var adminPaged = await _api.CallAsync<PagedPage<PagedCollectionItem>>(
            HttpMethod.Get, "/api/collections/paged?pageSize=50", admin);
        Assert.Equal(HttpStatusCode.OK, adminPaged.Status);
        Assert.DoesNotContain(adminPaged.Data!.Items, c => c.Id == hidden.Id);
        Assert.Equal(full.Count, adminPaged.Data.Total);

        // 所有条目都标记为已发布，且字段与现有列表逐项一致
        Assert.All(paged, c => Assert.True(c.IsPublished));
        foreach (var item in paged)
        {
            var expected = full.Single(c => c.Id == item.Id);
            Assert.Equal(expected.Title, item.Title);
            Assert.Equal(expected.Slug, item.Slug);
            Assert.Equal(expected.Description, item.Description);
            Assert.Equal(expected.CoverImage, item.CoverImage);
            Assert.Equal(expected.SortOrder, item.SortOrder);
            Assert.Equal(expected.IsPublished, item.IsPublished);
            Assert.Equal(expected.PostCount, item.PostCount);
            Assert.Equal(expected.Version, item.Version);
        }

        // 排序：SortOrder 升序；first 在 second 之前
        for (var i = 1; i < paged.Count; i++)
            Assert.True(paged[i - 1].SortOrder <= paged[i].SortOrder,
                $"专栏列表应按 SortOrder 升序：{paged[i - 1].SortOrder} > {paged[i].SortOrder}");
        Assert.True(paged.FindIndex(c => c.Id == first.Id) < paged.FindIndex(c => c.Id == second.Id),
            "SortOrder 更小的专栏应排在前面");

        // PostCount：second 只统计 2 篇已发布文章（草稿不计入）
        var secondItem = paged.Single(c => c.Id == second.Id);
        Assert.Equal(2, secondItem.PostCount);
        Assert.Equal(2, full.Single(c => c.Id == second.Id).PostCount);
    }

    [Fact]
    public async Task 专栏列表分页_参数归一化_上限_越界与非法类型不返回500()
    {
        // 同前：对比现有列表前先清缓存，避免旧列表缓存与分页直读库的数据集不一致
        await InvalidatePublicCachesAsync();

        var fullResp = await _api.CallAsync<List<PagedCollectionItem>>(HttpMethod.Get, "/api/collections");
        Assert.True(fullResp.Status == HttpStatusCode.OK && fullResp.Data is not null);
        var total = fullResp.Data!.Count;

        // 缺省：page=1、pageSize=12
        var defaultPage = await CallPagedCollectionsAsync("/api/collections/paged");
        Assert.Equal(1, defaultPage.Page);
        Assert.Equal(12, defaultPage.PageSize);
        Assert.Equal(total, defaultPage.Total);
        Assert.Equal((int)Math.Ceiling(total / 12.0), defaultPage.TotalPages);
        Assert.Equal(Math.Min(12, total), defaultPage.Items.Count);

        // pageSize 超过上限 50 → 50
        foreach (var pageSize in new[] { 51, 1000 })
        {
            var over = await CallPagedCollectionsAsync($"/api/collections/paged?pageSize={pageSize}");
            Assert.Equal(50, over.PageSize);
            Assert.Equal(Math.Min(50, total), over.Items.Count);
            Assert.Equal(total, over.Total);
        }

        // pageSize < 1 → 缺省 12
        foreach (var pageSize in new[] { 0, -5 })
        {
            var under = await CallPagedCollectionsAsync($"/api/collections/paged?pageSize={pageSize}");
            Assert.Equal(12, under.PageSize);
            Assert.Equal(Math.Min(12, total), under.Items.Count);
        }

        // page < 1 → 1
        foreach (var page in new[] { 0, -7 })
        {
            var normalized = await CallPagedCollectionsAsync($"/api/collections/paged?page={page}");
            Assert.Equal(1, normalized.Page);
            Assert.Equal(12, normalized.PageSize);
            Assert.Equal(total, normalized.Total);
        }

        // pageSize=1 正常生效
        var single = await CallPagedCollectionsAsync("/api/collections/paged?pageSize=1");
        Assert.Equal(1, single.PageSize);
        Assert.Equal(Math.Min(1, total), single.Items.Count);

        // 页码越界：空 Items + 正确 Total/TotalPages，Page/PageSize 为归一化后的请求值
        var totalPages = (int)Math.Ceiling(total / 12.0);
        var beyondPage = totalPages + 3;
        var beyond = await CallPagedCollectionsAsync($"/api/collections/paged?page={beyondPage}");
        Assert.Equal(beyondPage, beyond.Page);
        Assert.Equal(12, beyond.PageSize);
        Assert.Empty(beyond.Items);
        Assert.Equal(total, beyond.Total);
        Assert.Equal(totalPages, beyond.TotalPages);

        // 超大 page：不能因 (page-1)*pageSize 溢出而 500
        var huge = await CallPagedCollectionsAsync("/api/collections/paged?page=2147483647&pageSize=50");
        Assert.Equal(2147483647, huge.Page);
        Assert.Equal(50, huge.PageSize);
        Assert.Empty(huge.Items);
        Assert.Equal(total, huge.Total);
        Assert.Equal((int)Math.Ceiling(total / 50.0), huge.TotalPages);

        // 非法类型沿用现有统一错误响应（400/4001），不是 500
        foreach (var query in new[] { "page=abc", "pageSize=abc" })
        {
            var (status, code, _, _) = await _api.CallAsync<object>(
                HttpMethod.Get, $"/api/collections/paged?{query}");
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal(Codes.InvalidArgument, code);
        }
    }

    // ================================================================ 专栏详情分页

    [Fact]
    public async Task 专栏详情分页_元数据完整_只含已发布文章_按专栏内排序_与现有详情一致()
    {
        var admin = await AdminAsync();
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var collection = await CreateCollectionAsync(admin, $"col-detail-paged-{suffix}", isPublished: true, sortOrder: 0);

        var p1 = await CreatePostAsync(admin, publish: true);
        var p2 = await CreatePostAsync(admin, publish: true);
        var p3 = await CreatePostAsync(admin, publish: true);
        var draft = await CreatePostAsync(admin, publish: false);
        var toDelete = await CreatePostAsync(admin, publish: true);

        // 专栏内顺序：p3(0), draft(1), p1(2), toDelete(3), p2(4)
        await SetPostsAsync(admin, collection.Id, collection.Version, [p3.Id, draft.Id, p1.Id, toDelete.Id, p2.Id]);

        // 软删其中一篇已发布文章：分页与现有详情都应排除它
        var deleteResp = await _api.CallAsync<object>(
            HttpMethod.Delete, $"/api/posts/{toDelete.Id}?version={toDelete.Version}", admin);
        Assert.Equal(HttpStatusCode.OK, deleteResp.Status);

        // 现有详情（对照组）
        var fullResp = await _api.CallAsync<PagedCollectionDetail>(
            HttpMethod.Get, $"/api/collections/{collection.Slug}");
        Assert.True(fullResp.Status == HttpStatusCode.OK && fullResp.Code == Codes.Ok && fullResp.Data is not null,
            $"读取现有专栏详情失败 {fullResp.Status}/{fullResp.Code} {fullResp.Message}");
        var full = fullResp.Data!;
        Assert.Equal(3, full.PostCount);
        Assert.Equal([p3.Id, p1.Id, p2.Id], full.Posts.Select(p => p.Id).ToArray());

        // 分页遍历（pageSize=2 → 2 页）
        var pagedPosts = new List<PagedCollectionPostItem>();
        var page = 1;
        while (true)
        {
            var (status, code, data, message) = await _api.CallAsync<PagedCollectionDetailPaged>(
                HttpMethod.Get, $"/api/collections/{collection.Slug}/paged?page={page}&pageSize=2");
            Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
                $"专栏详情分页失败 page={page} {status}/{code} {message}");

            // 元数据与现有详情完全一致
            Assert.Equal(full.Id, data!.Collection.Id);
            Assert.Equal(full.Title, data.Collection.Title);
            Assert.Equal(full.Slug, data.Collection.Slug);
            Assert.Equal(full.Description, data.Collection.Description);
            Assert.Equal(full.CoverImage, data.Collection.CoverImage);
            Assert.Equal(full.SortOrder, data.Collection.SortOrder);
            Assert.Equal(full.IsPublished, data.Collection.IsPublished);
            Assert.Equal(full.PostCount, data.Collection.PostCount);
            Assert.Equal(full.Version, data.Collection.Version);

            // 分页元信息：Total 为已发布文章总数（不是当前页条数），
            // Collection.PostCount 也始终是总数
            Assert.Equal(page, data.Posts.Page);
            Assert.Equal(2, data.Posts.PageSize);
            Assert.Equal(3, data.Posts.Total);
            Assert.Equal(2, data.Posts.TotalPages);
            Assert.Equal(3, data.Collection.PostCount);

            pagedPosts.AddRange(data.Posts.Items);
            if (pagedPosts.Count >= 3) break;
            page++;
        }

        // 只含已发布且未软删文章，草稿/软删都不出现
        Assert.DoesNotContain(pagedPosts, p => p.Id == draft.Id);
        Assert.DoesNotContain(pagedPosts, p => p.Id == toDelete.Id);
        Assert.All(pagedPosts, p => Assert.NotNull(p.PublishedAt));

        // 顺序与内容与现有详情完全一致（按专栏内 SortOrder，稳定排序）
        Assert.Equal(
            full.Posts.Select(p => (p.Id, p.Title, p.Slug, p.Summary, p.CoverImage, p.PublishedAt, p.ViewCount, p.SortOrder)),
            pagedPosts.Select(p => (p.Id, p.Title, p.Slug, p.Summary, p.CoverImage, p.PublishedAt, p.ViewCount, p.SortOrder)));
        Assert.Equal([p3.Id, p1.Id, p2.Id], pagedPosts.Select(p => p.Id).ToArray());
    }

    [Fact]
    public async Task 专栏详情分页_参数归一化_上限越界_slug规范化_非法类型()
    {
        var admin = await AdminAsync();
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var collection = await CreateCollectionAsync(admin, $"col-detail-ctl-{suffix}", isPublished: true, sortOrder: 0);

        var post = await CreatePostAsync(admin, publish: true);
        await SetPostsAsync(admin, collection.Id, collection.Version, [post.Id]);

        // slug 规范化：大写（并夹带空格）仍能命中 trim + lower 后的 slug
        var messySlug = Uri.EscapeDataString($"  {collection.Slug.ToUpperInvariant()}  ");
        var (caseStatus, caseCode, caseData, caseMessage) = await _api.CallAsync<PagedCollectionDetailPaged>(
            HttpMethod.Get, $"/api/collections/{messySlug}/paged");
        Assert.True(caseStatus == HttpStatusCode.OK && caseCode == Codes.Ok && caseData is not null,
            $"slug 规范化后应命中专栏 {caseStatus}/{caseCode} {caseMessage}");
        Assert.Equal(collection.Id, caseData!.Collection.Id);

        // 缺省：page=1、pageSize=12
        var defaultPage = await CallDetailPagedAsync(collection.Slug, "");
        Assert.Equal(1, defaultPage.Posts.Page);
        Assert.Equal(12, defaultPage.Posts.PageSize);
        Assert.Equal(1, defaultPage.Posts.Total);
        Assert.Equal(1, defaultPage.Posts.TotalPages);
        Assert.Single(defaultPage.Posts.Items);

        // pageSize 超过上限 50 → 50
        foreach (var pageSize in new[] { 51, 1000 })
        {
            var over = await CallDetailPagedAsync(collection.Slug, $"pageSize={pageSize}");
            Assert.Equal(50, over.Posts.PageSize);
        }

        // pageSize < 1 → 12
        foreach (var pageSize in new[] { 0, -3 })
        {
            var under = await CallDetailPagedAsync(collection.Slug, $"pageSize={pageSize}");
            Assert.Equal(12, under.Posts.PageSize);
        }

        // page < 1 → 1
        foreach (var page in new[] { 0, -9 })
        {
            var normalized = await CallDetailPagedAsync(collection.Slug, $"page={page}");
            Assert.Equal(1, normalized.Posts.Page);
            Assert.Equal(1, normalized.Posts.Total);
        }

        // 页码越界：空 Items + 正确 Total/TotalPages，Collection.PostCount 仍是总数
        var beyond = await CallDetailPagedAsync(collection.Slug, "page=999&pageSize=50");
        Assert.Equal(999, beyond.Posts.Page);
        Assert.Equal(50, beyond.Posts.PageSize);
        Assert.Empty(beyond.Posts.Items);
        Assert.Equal(1, beyond.Posts.Total);
        Assert.Equal(1, beyond.Posts.TotalPages);
        Assert.Equal(1, beyond.Collection.PostCount);

        // 超大 page：不能溢出 500
        var huge = await CallDetailPagedAsync(collection.Slug, "page=2147483647&pageSize=50");
        Assert.Equal(2147483647, huge.Posts.Page);
        Assert.Equal(50, huge.Posts.PageSize);
        Assert.Empty(huge.Posts.Items);
        Assert.Equal(1, huge.Posts.Total);
        Assert.Equal(1, huge.Posts.TotalPages);

        // 非法类型沿用现有统一响应（400/4001）
        foreach (var query in new[] { "page=abc", "pageSize=abc" })
        {
            var (status, code, _, _) = await _api.CallAsync<object>(
                HttpMethod.Get, $"/api/collections/{collection.Slug}/paged?{query}");
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal(Codes.InvalidArgument, code);
        }
    }

    [Fact]
    public async Task 专栏详情分页_未发布或不存在_404_管理员可看未发布专栏但文章仍只含已发布()
    {
        var admin = await AdminAsync();
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var hidden = await CreateCollectionAsync(admin, $"col-detail-hidden-{suffix}", isPublished: false, sortOrder: 0);

        var published = await CreatePostAsync(admin, publish: true);
        var draft = await CreatePostAsync(admin, publish: false);
        await SetPostsAsync(admin, hidden.Id, hidden.Version, [draft.Id, published.Id]);

        // 匿名：未发布专栏表现为不存在（404 / 4040），与现有 {slug} 详情一致
        var anon = await _api.CallAsync<PagedCollectionDetailPaged>(
            HttpMethod.Get, $"/api/collections/{hidden.Slug}/paged");
        Assert.Equal(HttpStatusCode.NotFound, anon.Status);
        Assert.Equal(Codes.NotFound, anon.Code);

        var anonExisting = await _api.CallAsync<PagedCollectionDetail>(
            HttpMethod.Get, $"/api/collections/{hidden.Slug}");
        Assert.Equal(HttpStatusCode.NotFound, anonExisting.Status);
        Assert.Equal(Codes.NotFound, anonExisting.Code);

        // 非 Admin（Author 角色）同样 404，不暴露存在性
        var authorToken = await CreateAuthorAndLoginAsync("paged-author");
        var author = await _api.CallAsync<PagedCollectionDetailPaged>(
            HttpMethod.Get, $"/api/collections/{hidden.Slug}/paged", authorToken);
        Assert.Equal(HttpStatusCode.NotFound, author.Status);
        Assert.Equal(Codes.NotFound, author.Code);

        // 管理员：可查看未发布专栏元数据，但 Posts 仍只返回已发布文章
        var adminResp = await _api.CallAsync<PagedCollectionDetailPaged>(
            HttpMethod.Get, $"/api/collections/{hidden.Slug}/paged", admin);
        Assert.True(adminResp.Status == HttpStatusCode.OK && adminResp.Code == Codes.Ok && adminResp.Data is not null,
            $"管理员读取未发布专栏详情分页失败 {adminResp.Status}/{adminResp.Code} {adminResp.Message}");
        Assert.False(adminResp.Data!.Collection.IsPublished);
        Assert.Equal(1, adminResp.Data.Collection.PostCount);
        Assert.Equal(1, adminResp.Data.Posts.Total);
        var only = Assert.Single(adminResp.Data.Posts.Items);
        Assert.Equal(published.Id, only.Id);
        Assert.NotNull(only.PublishedAt);
        Assert.DoesNotContain(adminResp.Data.Posts.Items, p => p.Id == draft.Id);

        // 不存在：404 / 4040
        var missing = await _api.CallAsync<PagedCollectionDetailPaged>(
            HttpMethod.Get, $"/api/collections/no-such-{Guid.NewGuid():N}/paged");
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
        Assert.Equal(Codes.NotFound, missing.Code);
    }

    // ================================================================ 归档分页

    [Fact]
    public async Task 归档分页_与全量归档的分组和条目完全一致_跨年跨月UTC口径且只含已发布()
    {
        var admin = await AdminAsync();
        var seeded = new List<Guid>();

        try
        {
            // 覆盖：跨年、跨月、重复发布时间（验证 Id 降序稳定排序）、
            // 以及非 UTC 偏移在 UTC 下落到相邻年/月（与现有全量归档口径对比）
            var sameTime = new DateTimeOffset(2025, 2, 20, 12, 0, 0, TimeSpan.Zero);
            var earlierInFeb = new DateTimeOffset(2025, 2, 19, 12, 0, 0, TimeSpan.Zero);
            var utcNextDay = new DateTimeOffset(2025, 12, 31, 23, 30, 0, TimeSpan.FromHours(-5)); // UTC 2026-01-01
            var utcPrevDay = new DateTimeOffset(2026, 1, 1, 0, 30, 0, TimeSpan.FromHours(8));  // UTC 2025-12-31

            var planned = new[]
            {
                new DateTimeOffset(2024, 12, 15, 10, 0, 0, TimeSpan.Zero),
                utcPrevDay,
                new DateTimeOffset(2025, 1, 5, 8, 0, 0, TimeSpan.FromHours(8)),
                earlierInFeb,
                sameTime,
                sameTime,
                utcNextDay,
            };

            var seededAt = new List<(DateTimeOffset At, Guid Id)>();
            foreach (var at in planned)
            {
                var id = await SeedPublishedPostAtAsync(admin, at);
                seeded.Add(id);
                seededAt.Add((at, id));
            }

            // 草稿不应出现在归档（全量与分页均如此）
            var draft = await CreatePostAsync(admin, publish: false);
            seeded.Add(draft.Id);

            // 已发布但软删的文章同样不应出现
            var toDelete = await CreatePostAsync(admin, publish: true);
            var deleteResp = await _api.CallAsync<object>(
                HttpMethod.Delete, $"/api/posts/{toDelete.Id}?version={toDelete.Version}", admin);
            Assert.Equal(HttpStatusCode.OK, deleteResp.Status);
            seeded.Add(toDelete.Id);

            // 直接改库时间不会自动清缓存，手动清掉文章缓存后再对比新旧接口
            await InvalidatePublicCachesAsync();

            var fullResp = await _api.CallAsync<List<PagedArchiveGroup>>(HttpMethod.Get, "/api/posts/archives");
            Assert.True(fullResp.Status == HttpStatusCode.OK && fullResp.Code == Codes.Ok && fullResp.Data is not null,
                $"读取现有全量归档失败 {fullResp.Status}/{fullResp.Code} {fullResp.Message}");
            var full = fullResp.Data!;

            // 全量归档排序：年份降序、月份降序；组内发布时间降序、同时间 Id 降序
            for (var i = 1; i < full.Count; i++)
            {
                Assert.True(full[i - 1].Year > full[i].Year
                            || (full[i - 1].Year == full[i].Year && full[i - 1].Month > full[i].Month),
                    $"月份组应按年月降序：{full[i - 1].Year}-{full[i - 1].Month} 在 {full[i].Year}-{full[i].Month} 之前");
            }

            foreach (var group in full)
            {
                for (var i = 1; i < group.Items.Count; i++)
                {
                    var prev = group.Items[i - 1];
                    var cur = group.Items[i];
                    Assert.True(prev.PublishedAt > cur.PublishedAt
                                || (prev.PublishedAt == cur.PublishedAt && prev.Id.CompareTo(cur.Id) > 0),
                        $"组内应按 PublishedAt 降序、Id 降序：{prev.Id}@{prev.PublishedAt:O} 在 {cur.Id}@{cur.PublishedAt:O} 之前");
                }
            }

            // 草稿与软删不出现
            var fullItemIds = full.SelectMany(g => g.Items).Select(i => i.Id).ToList();
            Assert.DoesNotContain(draft.Id, fullItemIds);
            Assert.DoesNotContain(toDelete.Id, fullItemIds);

            // UTC 归属口径：-05:00 的 12-31 23:30 属于 2026-01；+08:00 的 01-01 00:30 属于 2025-12
            var utcNextId = seededAt.Single(x => x.At == utcNextDay).Id;
            var utcPrevId = seededAt.Single(x => x.At == utcPrevDay).Id;
            Assert.Contains(full.Single(g => g.Year == 2026 && g.Month == 1).Items, i => i.Id == utcNextId);
            Assert.Contains(full.Single(g => g.Year == 2025 && g.Month == 12).Items, i => i.Id == utcPrevId);

            // 同时间戳的两篇：组内按 Id 降序稳定排序（与全量归档一致）
            var sameTimeIds = seededAt.Where(x => x.At == sameTime).Select(x => x.Id).ToHashSet();
            var febGroup = full.Single(g => g.Year == 2025 && g.Month == 2);
            var sameTimeOrder = febGroup.Items.Where(i => sameTimeIds.Contains(i.Id)).Select(i => i.Id).ToList();
            Assert.Equal(2, sameTimeOrder.Count);
            Assert.Equal(
                sameTimeIds.OrderByDescending(id => id.ToString("D"), StringComparer.Ordinal).ToList(),
                sameTimeOrder);
            var earlierIndex = febGroup.Items.FindIndex(i => i.Id == seededAt.Single(x => x.At == earlierInFeb).Id);
            Assert.True(earlierIndex > 0, "更早发布的文章应排在后面");
            Assert.All(
                febGroup.Items.Select((item, index) => (item, index)).Where(x => sameTimeIds.Contains(x.item.Id)),
                x => Assert.True(x.index < earlierIndex, "同时间文章应按 Id 降序排在更早文章之前"));

            // 分页遍历（pageSize=2，确保多页）：拼接后与全量归档逐组、逐条、逐字段完全一致
            var collected = new List<PagedArchiveGroup>();
            var page = 1;
            while (true)
            {
                var (status, code, paged, message) = await _api.CallAsync<PagedArchivePage>(
                    HttpMethod.Get, $"/api/posts/archives/paged?page={page}&pageSize=2");
                Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && paged is not null,
                    $"归档分页失败 page={page} {status}/{code} {message}");

                Assert.Equal(page, paged!.Page);
                Assert.Equal(2, paged.PageSize);
                Assert.Equal(full.Count, paged.TotalGroups);
                Assert.Equal(full.Sum(g => g.Items.Count), paged.TotalPosts);
                Assert.Equal((long)page * 2 < paged.TotalGroups, paged.HasMore);

                collected.AddRange(paged.Groups);
                if (!paged.HasMore) break;
                page++;
                Assert.True(page < 100, "归档分页未收敛");
            }

            Assert.Equal(full.Count, collected.Count);
            for (var i = 0; i < full.Count; i++)
            {
                Assert.Equal(full[i].Year, collected[i].Year);
                Assert.Equal(full[i].Month, collected[i].Month);
                Assert.Equal(
                    full[i].Items.Select(x => (x.Id, x.Title, x.Slug, x.PublishedAt)),
                    collected[i].Items.Select(x => (x.Id, x.Title, x.Slug, x.PublishedAt)));
            }

            // 跨页无重复
            var collectedIds = collected.SelectMany(g => g.Items).Select(i => i.Id).ToList();
            Assert.Equal(collectedIds.Count, collectedIds.Distinct().Count());

            // 分页同样不包含草稿与软删
            Assert.DoesNotContain(draft.Id, collectedIds);
            Assert.DoesNotContain(toDelete.Id, collectedIds);
        }
        finally
        {
            await DeletePostsHardAsync(seeded);
        }
    }

    [Fact]
    public async Task 归档分页_默认值上限越界与非法类型不返回500()
    {
        var admin = await AdminAsync();
        var seeded = new List<Guid>();

        try
        {
            // 固定播种 3 个不同月份，保证存在多个组
            foreach (var at in new[]
                     {
                         new DateTimeOffset(2023, 1, 15, 10, 0, 0, TimeSpan.Zero),
                         new DateTimeOffset(2023, 2, 15, 10, 0, 0, TimeSpan.Zero),
                         new DateTimeOffset(2023, 3, 15, 10, 0, 0, TimeSpan.Zero),
                     })
            {
                seeded.Add(await SeedPublishedPostAtAsync(admin, at));
            }

            await InvalidatePublicCachesAsync();

            var fullResp = await _api.CallAsync<List<PagedArchiveGroup>>(HttpMethod.Get, "/api/posts/archives");
            Assert.True(fullResp.Status == HttpStatusCode.OK && fullResp.Data is not null);
            var full = fullResp.Data!;
            var totalPosts = full.Sum(g => g.Items.Count);
            var totalGroups = full.Count;
            Assert.True(totalGroups >= 3, $"至少应有 3 个归档月份组，实际 {totalGroups}");

            // 缺省：page=1、pageSize=6，返回前 min(6, TotalGroups) 组
            var defaultPage = await CallPagedArchivesAsync("/api/posts/archives/paged");
            Assert.Equal(1, defaultPage.Page);
            Assert.Equal(6, defaultPage.PageSize);
            Assert.Equal(totalPosts, defaultPage.TotalPosts);
            Assert.Equal(totalGroups, defaultPage.TotalGroups);
            Assert.Equal((long)6 < totalGroups, defaultPage.HasMore);
            Assert.Equal(Math.Min(6, totalGroups), defaultPage.Groups.Count);
            AssertArchiveGroupsEqual(full.Take(Math.Min(6, totalGroups)).ToList(), defaultPage.Groups);

            // pageSize 上限 24：超过取 24
            foreach (var pageSize in new[] { 25, 1000 })
            {
                var over = await CallPagedArchivesAsync($"/api/posts/archives/paged?pageSize={pageSize}");
                Assert.Equal(24, over.PageSize);
                Assert.Equal(Math.Min(24, totalGroups), over.Groups.Count);
                Assert.Equal(totalGroups, over.TotalGroups);
                Assert.Equal(totalPosts, over.TotalPosts);
                AssertArchiveGroupsEqual(full.Take(Math.Min(24, totalGroups)).ToList(), over.Groups);
            }

            // pageSize < 1 → 缺省 6
            foreach (var pageSize in new[] { 0, -5 })
            {
                var under = await CallPagedArchivesAsync($"/api/posts/archives/paged?pageSize={pageSize}");
                Assert.Equal(6, under.PageSize);
                Assert.Equal(Math.Min(6, totalGroups), under.Groups.Count);
            }

            // pageSize=1 合法（最小 1），每页一个组
            var single = await CallPagedArchivesAsync("/api/posts/archives/paged?pageSize=1");
            Assert.Equal(1, single.PageSize);
            Assert.Single(single.Groups);
            AssertArchiveGroupsEqual(full.Take(1).ToList(), single.Groups);
            Assert.Equal((long)1 < totalGroups, single.HasMore);

            // page < 1 → 1
            foreach (var page in new[] { 0, -3 })
            {
                var normalized = await CallPagedArchivesAsync($"/api/posts/archives/paged?page={page}&pageSize=1");
                Assert.Equal(1, normalized.Page);
                Assert.Equal(1, normalized.PageSize);
                AssertArchiveGroupsEqual(full.Take(1).ToList(), normalized.Groups);
            }

            // 页码越界：Groups=[]、HasMore=false，但 Total/Page/PageSize 仍正确
            var beyondPage = totalGroups + 5;
            var beyond = await CallPagedArchivesAsync($"/api/posts/archives/paged?page={beyondPage}&pageSize=2");
            Assert.Equal(beyondPage, beyond.Page);
            Assert.Equal(2, beyond.PageSize);
            Assert.Empty(beyond.Groups);
            Assert.False(beyond.HasMore);
            Assert.Equal(totalPosts, beyond.TotalPosts);
            Assert.Equal(totalGroups, beyond.TotalGroups);

            // 超大 page：不能因偏移计算溢出而 500
            var huge = await CallPagedArchivesAsync("/api/posts/archives/paged?page=2147483647&pageSize=24");
            Assert.Equal(2147483647, huge.Page);
            Assert.Equal(24, huge.PageSize);
            Assert.Empty(huge.Groups);
            Assert.False(huge.HasMore);
            Assert.Equal(totalPosts, huge.TotalPosts);
            Assert.Equal(totalGroups, huge.TotalGroups);

            // 非法类型沿用现有统一响应（400/4001）
            foreach (var query in new[] { "page=abc", "pageSize=abc" })
            {
                var (status, code, _, _) = await _api.CallAsync<object>(
                    HttpMethod.Get, $"/api/posts/archives/paged?{query}");
                Assert.Equal(HttpStatusCode.BadRequest, status);
                Assert.Equal(Codes.InvalidArgument, code);
            }
        }
        finally
        {
            await DeletePostsHardAsync(seeded);
        }
    }

    // ================================================================ 辅助

    private static void AssertArchiveGroupsEqual(List<PagedArchiveGroup> expected, List<PagedArchiveGroup> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Year, actual[i].Year);
            Assert.Equal(expected[i].Month, actual[i].Month);
            Assert.Equal(
                expected[i].Items.Select(x => (x.Id, x.Title, x.Slug, x.PublishedAt)),
                actual[i].Items.Select(x => (x.Id, x.Title, x.Slug, x.PublishedAt)));
        }
    }

    private async Task<PagedPage<PagedCollectionItem>> CallPagedCollectionsAsync(string path)
    {
        var (status, code, data, message) = await _api.CallAsync<PagedPage<PagedCollectionItem>>(
            HttpMethod.Get, path);
        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
            $"专栏列表分页失败 {path} {status}/{code} {message}");
        return data!;
    }

    private async Task<PagedCollectionDetailPaged> CallDetailPagedAsync(string slug, string query)
    {
        var path = $"/api/collections/{slug}/paged" + (query.Length == 0 ? "" : $"?{query}");
        var (status, code, data, message) = await _api.CallAsync<PagedCollectionDetailPaged>(HttpMethod.Get, path);
        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
            $"专栏详情分页失败 {path} {status}/{code} {message}");
        return data!;
    }

    private async Task<PagedArchivePage> CallPagedArchivesAsync(string path)
    {
        var (status, code, data, message) = await _api.CallAsync<PagedArchivePage>(HttpMethod.Get, path);
        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
            $"归档分页失败 {path} {status}/{code} {message}");
        return data!;
    }

    private async Task<PagedCollectionItem> CreateCollectionAsync(
        string token, string slug, bool isPublished, int sortOrder)
    {
        var (status, code, data, message) = await _api.CallAsync<PagedCollectionItem>(
            HttpMethod.Post, "/api/collections", token, new
            {
                title = $"分页测试专栏-{slug}",
                slug,
                description = "分页测试专栏",
                coverImage = "",
                sortOrder,
                isPublished,
            });

        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
            $"创建专栏失败 {status}/{code} {message}");
        return data!;
    }

    private async Task<PagedPostRef> CreatePostAsync(
        string token, bool publish, Guid[]? collectionIds = null)
    {
        var (status, code, data, message) = await _api.CallAsync<PagedPostRef>(
            HttpMethod.Post, "/api/posts", token, new
            {
                title = $"分页测试文章-{Guid.NewGuid():N}",
                content = "分页测试正文内容",
                summary = (string?)null,
                coverImage = "",
                categoryId = (Guid?)null,
                tagIds = Array.Empty<Guid>(),
                collectionIds = collectionIds ?? [],
                authorId = (Guid?)null,
                publish,
                slug = $"paged-{Guid.NewGuid():N}",
            });

        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
            $"创建文章失败 {status}/{code} {message}");
        return data!;
    }

    private async Task SetPostsAsync(string token, Guid collectionId, int version, Guid[] postIds)
    {
        var (status, code, data, message) = await _api.CallAsync<PagedCollectionDetail>(
            HttpMethod.Put, $"/api/collections/{collectionId}/posts", token, new { postIds, version });

        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
            $"设置专栏文章失败 {status}/{code} {message}");
    }

    /// <summary>通过真实接口创建已发布文章后，用 ExecuteUpdate 固定 PublishedAt（用于跨月/跨年/时区边界）。</summary>
    private async Task<Guid> SeedPublishedPostAtAsync(string token, DateTimeOffset publishedAt)
    {
        var post = await CreatePostAsync(token, publish: true);

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        // Npgsql 的 timestamptz 参数只接受 UTC 偏移；先转 UTC 再写入，库内仍是同一时刻
        var utc = publishedAt.ToUniversalTime();
        await db.Posts
            .Where(p => p.Id == post.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.PublishedAt, utc));

        return post.Id;
    }

    /// <summary>硬删除测试播种的文章（连同软删的），绕开全局软删过滤器，避免污染共享测试库。</summary>
    private async Task DeletePostsHardAsync(List<Guid> ids)
    {
        if (ids.Count == 0) return;

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
            await db.Posts.IgnoreQueryFilters()
                .Where(p => ids.Contains(p.Id))
                .ExecuteDeleteAsync();
        }

        await InvalidatePublicCachesAsync();
    }

    /// <summary>清掉公开读缓存（文章/专栏/SEO），避免直接改库后新旧接口读到旧缓存。</summary>
    private async Task InvalidatePublicCachesAsync()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var cache = scope.ServiceProvider.GetRequiredService<ICacheService>();
        await cache.RemoveByPrefixAsync(CacheKeys.PostsPrefix);
        await cache.RemoveAsync(CacheKeys.Collections);
        await cache.RemoveAsync(CacheKeys.CollectionsAll);
        await cache.RemoveByPrefixAsync(CacheKeys.SeoPrefix);
        await cache.RemoveAsync(CacheKeys.SiteStats);
    }

    private async Task<string> CreateAuthorAndLoginAsync(string prefix)
    {
        var admin = await AdminAsync();
        var email = $"{prefix}-{Guid.NewGuid():N}@example.com";
        const string password = "Author@12345";

        var (status, code, _, message) = await _api.CallAsync<object>(
            HttpMethod.Post, "/api/users", admin,
            new { email, password, role = "Author", authorId = (Guid?)null });

        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok,
            $"创建测试作者失败 {status}/{code} {message}");

        return await _api.LoginAsync(email, password);
    }
}

// ---- 测试用响应模型（只声明用到的字段）----

public sealed record PagedPage<T>(List<T> Items, int Page, int PageSize, int Total, int TotalPages);

public sealed record PagedCollectionItem(
    Guid Id,
    string Title,
    string Slug,
    string Description,
    string CoverImage,
    int SortOrder,
    bool IsPublished,
    int PostCount,
    int Version);

public sealed record PagedCollectionPostItem(
    Guid Id,
    string Title,
    string Slug,
    string Summary,
    string CoverImage,
    DateTimeOffset? PublishedAt,
    int ViewCount,
    int SortOrder);

public sealed record PagedCollectionDetail(
    Guid Id,
    string Title,
    string Slug,
    string Description,
    string CoverImage,
    int SortOrder,
    bool IsPublished,
    int PostCount,
    int Version,
    List<PagedCollectionPostItem> Posts);

public sealed record PagedCollectionDetailPaged(
    PagedCollectionItem Collection,
    PagedPage<PagedCollectionPostItem> Posts);

public sealed record PagedPostRef(Guid Id, int Version);

public sealed record PagedArchiveItem(Guid Id, string Title, string Slug, DateTimeOffset PublishedAt);

public sealed record PagedArchiveGroup(int Year, int Month, List<PagedArchiveItem> Items);

public sealed record PagedArchivePage(
    int TotalPosts,
    int TotalGroups,
    int Page,
    int PageSize,
    bool HasMore,
    List<PagedArchiveGroup> Groups);
