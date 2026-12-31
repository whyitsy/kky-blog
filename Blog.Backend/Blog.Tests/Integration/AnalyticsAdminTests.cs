using System.Net;
using System.Text.Json;
using Blog.Application.Interfaces;
using Blog.Application.Services.Analytics;
using Blog.Domain.Entities;
using Blog.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.Tests.Integration;

/// <summary>
/// 后台聚合接口测试：固定事件集断言 PV/UV/会话/有效阅读/读完/漏斗/搜索点击率/时区边界/新回访/地域/机器人，
/// 以及 AdminOnly 权限矩阵与参数校验。
/// 每个测试使用互不重叠的固定日期区间，避免缓存与共享测试库互相污染。
/// </summary>
[Collection(BlogApiCollection.Name)]
public sealed class AnalyticsAdminTests
{
    private readonly BlogApiFixture _fixture;
    private readonly ApiClient _api;
    private string? _adminToken;
    private string? _authorToken;

    public AnalyticsAdminTests(BlogApiFixture fixture)
    {
        _fixture = fixture;
        _api = new ApiClient(fixture.CreateClient());

        // 固定日期区间 + Redis 测试库随机 index 可能在多次运行间复用同一个 db index，
        // 若不清缓存，会读到上一轮（旧代码/旧数据）的聚合响应。每个用例前清掉 analytics 前缀。
        fixture.Factory.Services
            .GetRequiredService<ICacheService>()
            .RemoveByPrefixAsync(CacheKeys.AnalyticsPrefix)
            .GetAwaiter().GetResult();
    }

    private async Task<string> AdminAsync() =>
        _adminToken ??= await _api.LoginAsync("admin@example.com", "Admin@12345");

    private async Task<T> GetOkAsync<T>(string path)
    {
        var (status, code, data, message) = await _api.CallAsync<T>(
            HttpMethod.Get, path, await AdminAsync());
        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok,
            $"GET {path} 应返回 200/0，实际 {status}/{code} {message}");
        Assert.NotNull(data);
        return data!;
    }

    // ------------------------------------------------------------------ 总览口径

    [Fact]
    public async Task 总览_固定事件集断言PV_UV_会话_有效阅读_读完_Top文章_来源与趋势()
    {
        var p1 = await AnalyticsTestSupport.SeedPostAsync(_fixture, "标题 P1");
        var p2 = await AnalyticsTestSupport.SeedPostAsync(_fixture, "标题 P2");
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();

        // 历史锚点（上一周期之前）：让 dataSince <= 上一周期起始日，环比可用
        var anchor = AnalyticsTestSupport.MakeEvent(
            AnalyticsEventTypes.PageView, AnalyticsTestSupport.Local(2025, 5, 1, 10),
            visitorId: a, viewId: Guid.NewGuid(), targetType: "home", path: "/");

        // 上一周期（等长 2 天：2025-05-30 .. 2025-05-31）：1 次文章打开 + 1 次有效阅读、未读完
        var prevView = Guid.NewGuid();
        var prevEvents = new[]
        {
            AnalyticsTestSupport.MakeEvent(
                AnalyticsEventTypes.PageView, AnalyticsTestSupport.Local(2025, 5, 30, 10),
                visitorId: a, viewId: prevView, targetType: "post", targetId: p1, targetSlug: "p1",
                path: "/post/p1"),
            AnalyticsTestSupport.MakeEvent(
                AnalyticsEventTypes.PageLeave, AnalyticsTestSupport.Local(2025, 5, 30, 10, 0, 15),
                visitorId: a, viewId: prevView, dwellMs: 15000, maxScrollPercent: 50),
        };

        // 本期（2025-06-01 .. 2025-06-02）
        var v1 = Guid.NewGuid();
        var v2 = Guid.NewGuid();
        var v3 = Guid.NewGuid();
        var v4 = Guid.NewGuid();
        var v5 = Guid.NewGuid();
        var v6 = Guid.NewGuid();
        var v7Bot = Guid.NewGuid();
        var v8 = Guid.NewGuid();
        var v9 = Guid.NewGuid();
        var currentEvents = new List<AnalyticsEvent>
        {
            // VA：文章 P1 有效阅读（12s，未读完）
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
                AnalyticsTestSupport.Local(2025, 6, 1, 10, 0, 0),
                visitorId: a, viewId: v1, targetType: "post", targetId: p1, targetSlug: "p1", path: "/post/p1"),
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageLeave,
                AnalyticsTestSupport.Local(2025, 6, 1, 10, 0, 15),
                visitorId: a, viewId: v1, dwellMs: 12000, maxScrollPercent: 30),
            // VA：文章 P2 未达有效阅读（5s 且 10%）
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
                AnalyticsTestSupport.Local(2025, 6, 1, 10, 5, 0),
                visitorId: a, viewId: v2, targetType: "post", targetId: p2, targetSlug: "p2", path: "/post/p2"),
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageLeave,
                AnalyticsTestSupport.Local(2025, 6, 1, 10, 6, 0),
                visitorId: a, viewId: v2, dwellMs: 5000, maxScrollPercent: 10),
            // VA：首页浏览（不计入文章打开/有效阅读），但计入 PV/UV/会话
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
                AnalyticsTestSupport.Local(2025, 6, 1, 10, 20, 0),
                visitorId: a, viewId: v3, targetType: "home", path: "/"),
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageLeave,
                AnalyticsTestSupport.Local(2025, 6, 1, 10, 21, 0),
                visitorId: a, viewId: v3, dwellMs: 20000, maxScrollPercent: 50),
            // VA：间隔 31 分钟 → 新会话；滚动 90% 但停留 9.5s → 有效阅读且读完（满足其一即可）
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
                AnalyticsTestSupport.Local(2025, 6, 1, 10, 52, 0),
                visitorId: a, viewId: v4, targetType: "post", targetId: p1, targetSlug: "p1", path: "/post/p1"),
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageLeave,
                AnalyticsTestSupport.Local(2025, 6, 1, 10, 53,0),
                visitorId: a, viewId: v4, dwellMs: 9500, maxScrollPercent: 90),
            // VB：有效阅读（15s）
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
                AnalyticsTestSupport.Local(2025, 6, 1, 11, 0, 0),
                visitorId: b, viewId: v5, targetType: "post", targetId: p2, targetSlug: "p2", path: "/post/p2"),
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageLeave,
                AnalyticsTestSupport.Local(2025, 6, 1, 11, 1, 0),
                visitorId: b, viewId: v5, dwellMs: 15000, maxScrollPercent: 20),
            // VB：只打开、无离页
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
                AnalyticsTestSupport.Local(2025, 6, 1, 11, 10, 0),
                visitorId: b, viewId: v6, targetType: "post", targetId: p2, targetSlug: "p2", path: "/post/p2"),
            // 机器人：不进入任何用户指标
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
                AnalyticsTestSupport.Local(2025, 6, 1, 12, 0, 0),
                visitorId: Guid.NewGuid(), viewId: v7Bot, targetType: "post", targetId: p1, targetSlug: "p1",
                path: "/post/p1", isBot: true),
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageLeave,
                AnalyticsTestSupport.Local(2025, 6, 1, 12, 0, 10),
                visitorId: Guid.NewGuid(), viewId: v7Bot, dwellMs: 60000, maxScrollPercent: 100, isBot: true),
            // Day 2：VA 读完（60s / 95%）
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
                AnalyticsTestSupport.Local(2025, 6, 2, 9, 0, 0),
                visitorId: a, viewId: v8, targetType: "post", targetId: p1, targetSlug: "p1", path: "/post/p1"),
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageLeave,
                AnalyticsTestSupport.Local(2025, 6, 2, 9, 1, 0),
                visitorId: a, viewId: v8, dwellMs: 60000, maxScrollPercent: 95),
            // Day 2：VB 恰好在阈值（10s / 25%）→ 有效阅读，未读完
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
                AnalyticsTestSupport.Local(2025, 6, 2, 9, 30, 0),
                visitorId: b, viewId: v9, targetType: "post", targetId: p2, targetSlug: "p2", path: "/post/p2"),
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageLeave,
                AnalyticsTestSupport.Local(2025, 6, 2, 9, 30, 10),
                visitorId: b, viewId: v9, dwellMs: 10000, maxScrollPercent: 25),
        };

        await AnalyticsTestSupport.SeedAsync(_fixture,
            new[] { anchor }.Concat(prevEvents).Concat(currentEvents).ToArray());

        var overview = await GetOkAsync<AnalyticsOverviewDto>(
            "/api/admin/analytics/overview?from=2025-06-01&to=2025-06-02");

        Assert.Equal("2025-06-01", overview.Range.From);
        Assert.Equal("2025-06-02", overview.Range.To);
        Assert.Equal("Asia/Shanghai", overview.Range.Timezone);
        Assert.Equal("Asia/Shanghai", overview.Timezone);
        Assert.NotNull(overview.DataSince);
        Assert.True(overview.HasData);
        Assert.True(overview.ComparisonAvailable);
        Assert.NotNull(overview.PreviousRange);
        Assert.Equal("2025-05-30", overview.PreviousRange!.From);
        Assert.Equal("2025-05-31", overview.PreviousRange.To);

        var metrics = overview.Metrics.ToDictionary(m => m.Key, m => m);
        Assert.Equal(8, metrics["pv"].Value);
        Assert.Equal(2, metrics["uv"].Value);
        Assert.Equal(5, metrics["sessions"].Value);
        Assert.Equal(7, metrics["postOpens"].Value);
        Assert.Equal(5, metrics["validReads"].Value);
        Assert.Equal(2, metrics["readsCompleted"].Value);
        Assert.Equal(0, metrics["searchCount"].Value);

        // 环比：上一周期 pv=1 uv=1 sessions=1 postOpens=1 validReads=1 readsCompleted=0 searchCount=0
        Assert.Equal(1, metrics["pv"].Previous);
        Assert.Equal(700, metrics["pv"].DeltaPercent);
        Assert.Equal(100, metrics["uv"].DeltaPercent);
        Assert.Equal(400, metrics["sessions"].DeltaPercent);
        Assert.Equal(600, metrics["postOpens"].DeltaPercent);
        Assert.Equal(400, metrics["validReads"].DeltaPercent);
        Assert.Equal(0, metrics["readsCompleted"].Previous);
        Assert.Null(metrics["readsCompleted"].DeltaPercent); // 上期为 0 不给百分比
        Assert.Null(metrics["searchCount"].DeltaPercent);

        Assert.Equal(0.7143, overview.Rates.ValidReadRate);
        Assert.Equal(0.2857, overview.Rates.ReadCompleteRate);

        Assert.Equal("day", overview.TrendGranularity);
        Assert.Equal(2, overview.Trend.Count);
        var day1 = overview.Trend[0];
        Assert.Equal("2025-06-01", day1.Date);
        Assert.Equal(6, day1.Pv);
        Assert.Equal(2, day1.Uv);
        Assert.Equal(3, day1.Sessions); // VA 两次会话 + VB 一次
        Assert.Equal(5, day1.PostOpens);
        Assert.Equal(3, day1.ValidReads);
        Assert.Equal(1, day1.ReadsCompleted);
        var day2 = overview.Trend[1];
        Assert.Equal("2025-06-02", day2.Date);
        Assert.Equal(2, day2.Pv);
        Assert.Equal(2, day2.Uv);
        Assert.Equal(2, day2.Sessions);
        Assert.Equal(2, day2.PostOpens);
        Assert.Equal(2, day2.ValidReads);
        Assert.Equal(1, day2.ReadsCompleted);

        Assert.Equal(2, overview.TopPosts.Count);
        var top1 = overview.TopPosts[0];
        Assert.Equal(p1, top1.PostId);
        Assert.Equal("p1", top1.Slug);
        Assert.Equal("标题 P1", top1.Title);
        Assert.Equal(3, top1.Opens);
        Assert.Equal(3, top1.ValidReads);
        Assert.Equal(2, top1.ReadsCompleted);
        var top2 = overview.TopPosts[1];
        Assert.Equal(p2, top2.PostId);
        Assert.Equal("标题 P2", top2.Title);
        Assert.Equal(4, top2.Opens);
        Assert.Equal(2, top2.ValidReads);
        Assert.Equal(0, top2.ReadsCompleted);

        var source = Assert.Single(overview.Sources);
        Assert.Equal("direct", source.SourceType);
        Assert.Equal(8, source.Pv);
        Assert.Equal(2, source.Uv);

        // 再请求一次：命中 Redis 缓存并反序列化回来，结果必须一致（缓存键含区间/时区/版本）
        var cached = await GetOkAsync<AnalyticsOverviewDto>(
            "/api/admin/analytics/overview?from=2025-06-01&to=2025-06-02");
        Assert.Equal(overview.Range, cached.Range);
        Assert.Equal(overview.DataSince, cached.DataSince);
        Assert.Equal(overview.ComparisonAvailable, cached.ComparisonAvailable);
        Assert.Equal(
            overview.Metrics.ToDictionary(m => m.Key, m => m.Value),
            cached.Metrics.ToDictionary(m => m.Key, m => m.Value));
        Assert.Equal(overview.TopPosts.Count, cached.TopPosts.Count);
        Assert.Equal(overview.Sources.Count, cached.Sources.Count);
        Assert.Equal(overview.Trend.Count, cached.Trend.Count);
    }

    [Fact]
    public async Task 总览_历史不足时关闭环比且不返回伪造百分比()
    {
        await AnalyticsTestSupport.SeedAsync(_fixture,
            AnalyticsTestSupport.MakeEvent(
                AnalyticsEventTypes.PageView, AnalyticsTestSupport.Local(2025, 4, 1, 10),
                viewId: Guid.NewGuid(), targetType: "home", path: "/"));

        var overview = await GetOkAsync<AnalyticsOverviewDto>(
            "/api/admin/analytics/overview?from=2025-04-01&to=2025-04-30");

        Assert.True(overview.HasData);
        Assert.NotNull(overview.DataSince);
        Assert.False(overview.ComparisonAvailable);
        Assert.Null(overview.PreviousRange);
        Assert.All(overview.Metrics, m =>
        {
            Assert.Null(m.Previous);
            Assert.Null(m.DeltaPercent);
        });
        // 该固定区间可能同时含本文件其它用例播种的 4 月事件，不断言精确 PV；
        // 关键是历史覆盖不足时不返回伪造的上期值/百分比
        Assert.True(overview.Metrics.Single(m => m.Key == "pv").Value >= 1);
    }

    [Fact]
    public async Task 总览_日期边界按站点时区且趋势按日分桶()
    {
        // 2026-09-01 23:59:59 与 2026-09-02 00:00:00（Asia/Shanghai）——UTC 分别是 15:59:59 与 16:00:00
        var day1 = new DateTimeOffset(2026, 9, 1, 15, 59, 59, TimeSpan.Zero);
        var day2 = new DateTimeOffset(2026, 9, 1, 16, 0, 0, TimeSpan.Zero);
        var visitor = Guid.NewGuid();
        await AnalyticsTestSupport.SeedAsync(_fixture,
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView, day1,
                visitorId: visitor, viewId: Guid.NewGuid(), targetType: "home", path: "/"),
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView, day2,
                visitorId: visitor, viewId: Guid.NewGuid(), targetType: "home", path: "/"));

        var overview = await GetOkAsync<AnalyticsOverviewDto>(
            "/api/admin/analytics/overview?from=2026-09-01&to=2026-09-02");
        Assert.Equal(2, overview.Metrics.Single(m => m.Key == "pv").Value);
        Assert.Equal(1, overview.Metrics.Single(m => m.Key == "uv").Value);
        // 两次事件相隔 1 秒 → 同一会话（跨自然日仍属同一会话）
        Assert.Equal(1, overview.Metrics.Single(m => m.Key == "sessions").Value);
        Assert.Equal(2, overview.Trend.Count);
        Assert.Equal("2026-09-01", overview.Trend[0].Date);
        Assert.Equal(1, overview.Trend[0].Pv);
        Assert.Equal(1, overview.Trend[0].Sessions);
        Assert.Equal("2026-09-02", overview.Trend[1].Date);
        Assert.Equal(1, overview.Trend[1].Pv);
        Assert.Equal(0, overview.Trend[1].Sessions); // 会话在 9/1 开始
    }

    [Fact]
    public async Task 总览_超过90天自动按周趋势且以周一为桶()
    {
        var visitor = Guid.NewGuid();
        await AnalyticsTestSupport.SeedAsync(_fixture,
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
                AnalyticsTestSupport.Local(2026, 5, 4, 10), visitorId: visitor, viewId: Guid.NewGuid(),
                targetType: "home", path: "/"),
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
                AnalyticsTestSupport.Local(2026, 5, 10, 10), visitorId: visitor, viewId: Guid.NewGuid(),
                targetType: "home", path: "/"),
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
                AnalyticsTestSupport.Local(2026, 5, 11, 10), visitorId: visitor, viewId: Guid.NewGuid(),
                targetType: "home", path: "/"));

        var overview = await GetOkAsync<AnalyticsOverviewDto>(
            "/api/admin/analytics/overview?from=2026-05-01&to=2026-08-15");

        Assert.Equal("week", overview.TrendGranularity);
        Assert.All(overview.Trend, t =>
        {
            var date = DateOnly.ParseExact(t.Date, "yyyy-MM-dd");
            Assert.Equal(DayOfWeek.Monday, date.DayOfWeek);
        });
        var may4 = overview.Trend.Single(t => t.Date == "2026-05-04");
        Assert.Equal(2, may4.Pv); // 5/4（周一）+ 5/10（周日）
        Assert.Equal(2, may4.Sessions);
        Assert.Equal(1, may4.Uv);
        var may11 = overview.Trend.Single(t => t.Date == "2026-05-11");
        Assert.Equal(1, may11.Pv);
        Assert.Equal(1, may11.Sessions);
        // 桶连续：从包含 5/1 的那一周（4/27 周一）到包含 8/15 的那一周（8/10 周一）
        Assert.Equal("2026-04-27", overview.Trend[0].Date);
        Assert.Equal("2026-08-10", overview.Trend[^1].Date);
    }

    // ------------------------------------------------------------------ 流量

    [Fact]
    public async Task 流量_来源结构_搜索社交外链_UTM与机器人占比()
    {
        var date = AnalyticsTestSupport.Local(2025, 7, 1, 10);
        var d1 = Guid.NewGuid();
        var d2 = Guid.NewGuid();
        var s1 = Guid.NewGuid();
        var s2 = Guid.NewGuid();
        var g1 = Guid.NewGuid();
        var r1 = Guid.NewGuid();
        var c1 = Guid.NewGuid();
        var bot = Guid.NewGuid();

        AnalyticsEvent Ev(Guid visitor, string sourceType, string? detail = null, string? host = null,
            bool isBot = false, string? utmSource = null, string? utmMedium = null, string? utmCampaign = null,
            int minutes = 0) =>
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView, date.AddMinutes(minutes),
                visitorId: visitor, viewId: Guid.NewGuid(), targetType: "home", path: "/",
                sourceType: sourceType, sourceDetail: detail, referrerHost: host, isBot: isBot,
                utmSource: utmSource, utmMedium: utmMedium, utmCampaign: utmCampaign);

        await AnalyticsTestSupport.SeedAsync(_fixture,
            Ev(d1, "direct", minutes: 1),
            Ev(d1, "direct", minutes: 2),
            Ev(d2, "direct", minutes: 3),
            Ev(d2, "direct", minutes: 4),
            Ev(s1, "search", "google", "google.com", minutes: 5),
            Ev(s1, "search", "google", "google.com", minutes: 6),
            Ev(s2, "search", "bing", "bing.com", minutes: 7),
            Ev(g1, "social", "github", "github.com", minutes: 8),
            Ev(g1, "social", "github", "github.com", minutes: 9),
            Ev(r1, "referral", "example.org", "example.org", minutes: 10),
            Ev(c1, "campaign", "newsletter", "news.example.com", utmSource: "newsletter",
                utmMedium: "email", utmCampaign: "spring", minutes: 11),
            Ev(c1, "campaign", "newsletter", "news.example.com", utmSource: "newsletter",
                utmMedium: "email", utmCampaign: "spring", minutes: 12),
            Ev(bot, "direct", isBot: true, minutes: 13));

        var traffic = await GetOkAsync<AnalyticsTrafficDto>(
            "/api/admin/analytics/traffic?from=2025-07-01&to=2025-07-31");

        Assert.True(traffic.HasData);
        Assert.NotNull(traffic.DataSince);

        var sources = traffic.Sources.ToDictionary(s => s.SourceType);
        Assert.Equal(4, sources["direct"].Pv);
        Assert.Equal(2, sources["direct"].Uv);
        Assert.Equal(3, sources["search"].Pv);
        Assert.Equal(2, sources["search"].Uv);
        Assert.Equal(2, sources["social"].Pv);
        Assert.Equal(2, sources["campaign"].Pv);
        Assert.Equal(1, sources["referral"].Pv);
        Assert.DoesNotContain("internal", sources.Keys);
        Assert.Equal("direct", traffic.Sources[0].SourceType);

        Assert.Equal(("google", 2), (traffic.TopSearchEngines[0].Key, traffic.TopSearchEngines[0].Pv));
        Assert.Equal(("bing", 1), (traffic.TopSearchEngines[1].Key, traffic.TopSearchEngines[1].Pv));
        Assert.Equal(("github", 2), (traffic.TopSocial[0].Key, traffic.TopSocial[0].Pv));
        Assert.Equal(("example.org", 1), (traffic.TopReferrers[0].Key, traffic.TopReferrers[0].Pv));

        var campaign = Assert.Single(traffic.Campaigns);
        Assert.Equal("newsletter", campaign.UtmSource);
        Assert.Equal("email", campaign.UtmMedium);
        Assert.Equal("spring", campaign.UtmCampaign);
        Assert.Equal(2, campaign.Pv);
        Assert.Equal(1, campaign.Uv);

        Assert.Equal(1, traffic.Bots.BotPageViews);
        Assert.Equal(12, traffic.Bots.HumanPageViews);
        Assert.Equal(0.0769, traffic.Bots.BotRatio);
    }

    // ------------------------------------------------------------------ 搜索

    [Fact]
    public async Task 搜索_词Top_零结果_按searchId点击率_最近搜索()
    {
        var s1 = Guid.NewGuid();
        var s2 = Guid.NewGuid();
        var s3 = Guid.NewGuid();
        var s4 = Guid.NewGuid();
        var s5Bot = Guid.NewGuid();
        var s9UnknownClick = Guid.NewGuid();
        var post = Guid.NewGuid();
        var visitor = Guid.NewGuid();

        static string Props(string query, int resultCount) =>
            JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["query"] = query,
                ["resultCount"] = resultCount,
            });

        AnalyticsEvent Submit(Guid searchId, string query, int resultCount, int minute, bool isBot = false) =>
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.SearchSubmit,
                AnalyticsTestSupport.Local(2025, 8, 1, 10, minute),
                visitorId: visitor, viewId: null, targetType: null, path: "/posts",
                searchId: searchId, properties: Props(query, resultCount), isBot: isBot);

        AnalyticsEvent Click(Guid searchId, int minute) =>
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.SearchResultClick,
                AnalyticsTestSupport.Local(2025, 8, 1, 10, minute),
                visitorId: visitor, viewId: null, targetType: "post", targetId: post, targetSlug: "p",
                path: "/posts", searchId: searchId);

        await AnalyticsTestSupport.SeedAsync(_fixture,
            Submit(s1, "vue", 5, 0),
            Click(s1, 1),
            Submit(s2, "vue", 0, 2),
            Submit(s3, "dotnet", 3, 3),
            Submit(s4, "x", 2, 4),
            Click(s4, 5),
            Submit(s5Bot, "botquery", 0, 6, isBot: true),
            Click(s9UnknownClick, 7)); // 没有对应 search_submit 的点击：不进入分子

        var search = await GetOkAsync<AnalyticsSearchDto>(
            "/api/admin/analytics/search?from=2025-08-01&to=2025-08-31");

        Assert.True(search.HasData);
        Assert.Equal(4, search.TotalSearches);
        Assert.Equal(3, search.SearchesWithResults);
        Assert.Equal(1, search.ZeroResultSearches);
        Assert.Equal(0.25, search.ZeroResultRate);
        Assert.Equal(2, search.SearchesWithClick);
        Assert.Equal(0.6667, search.ClickRate);

        Assert.Equal(3, search.TopQueries.Count);
        Assert.Equal(("vue", 2, 1),
            (search.TopQueries[0].Query, search.TopQueries[0].Count, search.TopQueries[0].ZeroResultCount));
        Assert.Equal(("dotnet", 1, 0),
            (search.TopQueries[1].Query, search.TopQueries[1].Count, search.TopQueries[1].ZeroResultCount));
        Assert.Equal(("x", 1, 0),
            (search.TopQueries[2].Query, search.TopQueries[2].Count, search.TopQueries[2].ZeroResultCount));

        var zero = Assert.Single(search.ZeroResultQueries);
        Assert.Equal(("vue", 1), (zero.Query, zero.Count));

        Assert.Equal(4, search.RecentSearches.Count);
        Assert.Equal(("x", s4, 2),
            (search.RecentSearches[0].Query, search.RecentSearches[0].SearchId,
                search.RecentSearches[0].ResultCount));
        Assert.Equal("dotnet", search.RecentSearches[1].Query);
        Assert.Equal("vue", search.RecentSearches[2].Query);
        Assert.Equal(s1, search.RecentSearches[3].SearchId);
        Assert.DoesNotContain(search.RecentSearches, r => r.Query == "botquery");
    }

    [Fact]
    public async Task 搜索_无数据区间返回空列表与null比率()
    {
        var search = await GetOkAsync<AnalyticsSearchDto>(
            "/api/admin/analytics/search?from=2025-08-20&to=2025-08-21");

        Assert.False(search.HasData);
        Assert.Equal(0, search.TotalSearches);
        Assert.Equal(0, search.SearchesWithResults);
        Assert.Equal(0, search.ZeroResultSearches);
        Assert.Null(search.ZeroResultRate);
        Assert.Equal(0, search.SearchesWithClick);
        Assert.Null(search.ClickRate);
        Assert.Empty(search.TopQueries);
        Assert.Empty(search.ZeroResultQueries);
        Assert.Empty(search.RecentSearches);
    }

    // ------------------------------------------------------------------ 读者

    [Fact]
    public async Task 读者_设备地域新回访活跃时段时长分桶与阅读漏斗()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var d = Guid.NewGuid();
        var bot = Guid.NewGuid();
        var postId = Guid.NewGuid();

        var va1 = Guid.NewGuid();
        var va2 = Guid.NewGuid();
        var va3 = Guid.NewGuid();
        var vb1 = Guid.NewGuid();
        var vc1 = Guid.NewGuid();
        var vd1 = Guid.NewGuid();
        var vbot = Guid.NewGuid();

        AnalyticsEvent Ev(string type, DateTimeOffset at, Guid visitor, Guid? viewId = null,
            string? targetType = null, Guid? targetId = null, string? targetSlug = null,
            int? dwell = null, short? scroll = null, bool isBot = false,
            string deviceType = "desktop", string browser = "chrome", string os = "windows",
            string? country = null, string? region = null, string? city = null,
            string? path = "/post/a") =>
            AnalyticsTestSupport.MakeEvent(type, at, visitorId: visitor, viewId: viewId,
                targetType: targetType, targetId: targetId, targetSlug: targetSlug, path: path,
                dwellMs: dwell, maxScrollPercent: scroll, isBot: isBot,
                deviceType: deviceType, browser: browser, os: os,
                country: country, region: region, city: city);

        await AnalyticsTestSupport.SeedAsync(_fixture,
            // 范围之外的历史：B 在 180 天窗口内（2026-02-01）；C 在窗口外（2025-09-01）
            Ev(AnalyticsEventTypes.PageView, AnalyticsTestSupport.Local(2026, 2, 1, 10), b,
                viewId: Guid.NewGuid(), targetType: "home", path: "/"),
            Ev(AnalyticsEventTypes.PageView, AnalyticsTestSupport.Local(2025, 9, 1, 10), c,
                viewId: Guid.NewGuid(), targetType: "home", path: "/"),

            // A（新访客）：3 次文章打开；第 1 次读完、第 2 次有效阅读、第 3 次无离页
            Ev(AnalyticsEventTypes.PageView, AnalyticsTestSupport.Local(2026, 4, 1, 10, 0), a,
                viewId: va1, targetType: "post", targetId: postId, targetSlug: "a",
                country: "中国", region: "广东省", city: "深圳市", path: "/post/a"),
            Ev(AnalyticsEventTypes.PageLeave, AnalyticsTestSupport.Local(2026, 4, 1, 10, 0, 15), a,
                viewId: va1, dwell: 15000, scroll: 100,
                country: "中国", region: "广东省", city: "深圳市", path: "/post/a"),
            Ev(AnalyticsEventTypes.PageView, AnalyticsTestSupport.Local(2026, 4, 1, 10, 5), a,
                viewId: va2, targetType: "post", targetId: postId, targetSlug: "a",
                country: "中国", region: "广东省", city: "深圳市", path: "/post/a"),
            Ev(AnalyticsEventTypes.PageLeave, AnalyticsTestSupport.Local(2026, 4, 1, 10, 5, 5), a,
                viewId: va2, dwell: 5000, scroll: 50,
                country: "中国", region: "广东省", city: "深圳市", path: "/post/a"),
            Ev(AnalyticsEventTypes.PageView, AnalyticsTestSupport.Local(2026, 4, 1, 10, 10), a,
                viewId: va3, targetType: "post", targetId: postId, targetSlug: "a",
                country: "中国", region: "广东省", city: "深圳市", path: "/post/a"),

            // B（回访）：移动端 Safari/iOS、美国，4s/10% → 不算有效阅读
            Ev(AnalyticsEventTypes.PageView, AnalyticsTestSupport.Local(2026, 4, 1, 11, 0), b,
                viewId: vb1, targetType: "post", targetId: postId, targetSlug: "a",
                deviceType: "mobile", browser: "safari", os: "ios",
                country: "美国", region: "加利福尼亚州", city: "洛杉矶", path: "/post/a"),
            Ev(AnalyticsEventTypes.PageLeave, AnalyticsTestSupport.Local(2026, 4, 1, 11, 0, 4), b,
                viewId: vb1, dwell: 4000, scroll: 10,
                deviceType: "mobile", browser: "safari", os: "ios",
                country: "美国", region: "加利福尼亚州", city: "洛杉矶", path: "/post/a"),

            // C（窗口外历史 → 新访客）：移动端 Firefox/Android，首页离页 70s
            Ev(AnalyticsEventTypes.PageView, AnalyticsTestSupport.Local(2026, 4, 1, 12, 0), c,
                viewId: vc1, targetType: "home", path: "/",
                deviceType: "mobile", browser: "firefox", os: "android"),
            Ev(AnalyticsEventTypes.PageLeave, AnalyticsTestSupport.Local(2026, 4, 1, 12, 1, 10), c,
                viewId: vc1, dwell: 70000, scroll: 5,
                deviceType: "mobile", browser: "firefox", os: "android", path: "/"),

            // D（新访客）：桌面 Edge，首页
            Ev(AnalyticsEventTypes.PageView, AnalyticsTestSupport.Local(2026, 4, 1, 13, 0), d,
                viewId: vd1, targetType: "home", path: "/",
                deviceType: "desktop", browser: "edge", os: "windows"),

            // 机器人：不进入任何指标
            Ev(AnalyticsEventTypes.PageView, AnalyticsTestSupport.Local(2026, 4, 1, 14, 0), bot,
                viewId: vbot, targetType: "post", targetId: postId, targetSlug: "a",
                isBot: true, path: "/post/a"),
            Ev(AnalyticsEventTypes.PageLeave, AnalyticsTestSupport.Local(2026, 4, 1, 14, 1, 40), bot,
                viewId: vbot, dwell: 100000, scroll: 100, isBot: true, path: "/post/a"));

        var audience = await GetOkAsync<AnalyticsAudienceDto>(
            "/api/admin/analytics/audience?from=2026-04-01&to=2026-04-30");

        Assert.True(audience.HasData);
        Assert.NotNull(audience.DataSince);

        var devices = audience.Devices.ToDictionary(x => x.Key!);
        Assert.Equal(4, devices["desktop"].Pv);
        Assert.Equal(2, devices["desktop"].Uv);
        Assert.Equal(2, devices["mobile"].Pv);
        Assert.Equal(2, devices["mobile"].Uv);
        Assert.False(devices.ContainsKey("bot"));

        var browsers = audience.Browsers.ToDictionary(x => x.Key!);
        Assert.Equal(3, browsers["chrome"].Pv);
        Assert.Equal(1, browsers["safari"].Pv);
        Assert.Equal(1, browsers["firefox"].Pv);
        Assert.Equal(1, browsers["edge"].Pv);

        var os = audience.Os.ToDictionary(x => x.Key!);
        Assert.Equal(4, os["windows"].Pv);
        Assert.Equal(1, os["ios"].Pv);
        Assert.Equal(1, os["android"].Pv);

        var countries = audience.Geo.Countries.ToDictionary(x => x.Country!);
        Assert.Equal(3, countries["中国"].Pv);
        Assert.Equal(1, countries["美国"].Pv);
        var regions = audience.Geo.Regions.ToDictionary(x => (x.Country!, x.Region!));
        Assert.Equal(3, regions[("中国", "广东省")].Pv);
        Assert.Equal(1, regions[("美国", "加利福尼亚州")].Pv);
        var cities = audience.Geo.Cities.ToDictionary(x => x.City!);
        Assert.Equal(3, cities["深圳市"].Pv);
        Assert.Equal(1, cities["洛杉矶"].Pv);

        Assert.Equal(3, audience.NewVsReturning.NewVisitors);   // A、C（历史在窗口外）、D
        Assert.Equal(1, audience.NewVsReturning.ReturningVisitors); // B
        Assert.Equal(0.75, audience.NewVsReturning.NewRatio);
        Assert.Equal(180, audience.NewVsReturning.WindowDays);
        Assert.True(audience.NewVsReturning.FullHistoryAvailable);

        // 2026-04-01 是周三（weekday=3）；A 在 10 点 3 次、B 11 点、C 12 点、D 13 点
        Assert.Equal(168, audience.ActiveHours.Count);
        var active = audience.ActiveHours.ToDictionary(h => (h.Weekday, h.Hour));
        Assert.Equal(3, active[(3, 10)].Pv);
        Assert.Equal(1, active[(3, 11)].Pv);
        Assert.Equal(1, active[(3, 12)].Pv);
        Assert.Equal(1, active[(3, 13)].Pv);
        Assert.Equal(0, active[(1, 0)].Pv);

        var buckets = audience.DwellBuckets.ToDictionary(x => x.Bucket);
        Assert.Equal(2, buckets["<10s"].Count);   // A2 5s、B 4s
        Assert.Equal(1, buckets["10-30s"].Count); // A1 15s
        Assert.Equal(0, buckets["30-60s"].Count);
        Assert.Equal(1, buckets["1-3min"].Count); // C 70s
        Assert.Equal(0, buckets["3-5min"].Count);
        Assert.Equal(0, buckets[">=5min"].Count);

        Assert.Equal(4, audience.ReadingFunnel.Opens);
        Assert.Equal(2, audience.ReadingFunnel.ValidReads);
        Assert.Equal(1, audience.ReadingFunnel.ReadsCompleted);
        Assert.Equal(0.5, audience.ReadingFunnel.ValidReadRate);
        Assert.Equal(0.25, audience.ReadingFunnel.ReadCompleteRate);

        Assert.Equal(10000, audience.ValidReadDwellMedianMs);
        Assert.Equal(10000, audience.ValidReadDwellAverageMs);
    }

    [Fact]
    public async Task 读者_数据历史不足180天时标注基于已记录历史()
    {
        await AnalyticsTestSupport.SeedAsync(_fixture,
            AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
                AnalyticsTestSupport.Local(2025, 4, 2, 10), viewId: Guid.NewGuid(),
                targetType: "home", path: "/"));

        var audience = await GetOkAsync<AnalyticsAudienceDto>(
            "/api/admin/analytics/audience?from=2025-04-01&to=2025-04-30");

        Assert.NotNull(audience.DataSince);
        Assert.Equal(180, audience.NewVsReturning.WindowDays);
        Assert.False(audience.NewVsReturning.FullHistoryAvailable);
        Assert.True(audience.NewVsReturning.NewVisitors >= 1);
        Assert.Equal(0, audience.NewVsReturning.ReturningVisitors);
    }

    // ------------------------------------------------------------------ 访问明细

    [Fact]
    public async Task 访问明细_分页筛选倒序_包含原始IP与机器人标记()
    {
        var e1 = AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
            AnalyticsTestSupport.Local(2025, 9, 10, 10), viewId: Guid.NewGuid(),
            path: "/visits-test/a", targetType: "post", targetSlug: "a",
            sourceType: "search", sourceDetail: "google", ipAddress: "198.51.100.20",
            deviceType: "mobile", browser: "safari", os: "ios");
        var e2 = AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
            AnalyticsTestSupport.Local(2025, 9, 10, 11), viewId: Guid.NewGuid(),
            path: "/visits-test/b", targetType: "home", sourceType: "referral",
            sourceDetail: "example.org", ipAddress: "203.0.113.10",
            properties: "{\"query\":\"vue\",\"resultCount\":1}");
        var e3 = AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
            AnalyticsTestSupport.Local(2025, 9, 10, 12), viewId: Guid.NewGuid(),
            path: "/visits-test/c", targetType: "home", isBot: true, sourceType: "direct");
        var e4 = AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
            AnalyticsTestSupport.Local(2025, 9, 10, 13), viewId: Guid.NewGuid(),
            path: "/other/path", targetType: "home", sourceType: "search");
        await AnalyticsTestSupport.SeedAsync(_fixture, e1, e2, e3, e4);

        var page1 = await GetOkAsync<AnalyticsVisitsDto>(
            "/api/admin/analytics/visits?from=2025-09-01&to=2025-09-30&path=/visits-test&page=1&pageSize=2");
        Assert.True(page1.HasData);
        Assert.NotNull(page1.DataSince);
        Assert.Equal(1, page1.Page);
        Assert.Equal(2, page1.PageSize);
        Assert.Equal(3, page1.Total);
        Assert.Equal(2, page1.Items.Count);
        // 按时间倒序：e3（12 点）在 e2（11 点）之前
        Assert.Equal(e3.EventId, page1.Items[0].EventId);
        Assert.True(page1.Items[0].IsBot);
        Assert.Equal("/visits-test/c", page1.Items[0].Path);
        Assert.Equal(e2.EventId, page1.Items[1].EventId);
        Assert.Equal("referral", page1.Items[1].SourceType);
        Assert.Equal("203.0.113.10", page1.Items[1].IpAddress);
        var properties = page1.Items[1].Properties;
        Assert.True(properties.HasValue, "访问明细应返回事件 Properties（jsonb 反序列化为对象）");
        Assert.Equal("vue", properties.GetValueOrDefault().GetProperty("query").GetString());
        Assert.Equal(1, properties.GetValueOrDefault().GetProperty("resultCount").GetInt32());

        var page2 = await GetOkAsync<AnalyticsVisitsDto>(
            "/api/admin/analytics/visits?from=2025-09-01&to=2025-09-30&path=/visits-test&page=2&pageSize=2");
        Assert.Equal(3, page2.Total);
        var last = Assert.Single(page2.Items);
        Assert.Equal(e1.EventId, last.EventId);
        Assert.Equal("198.51.100.20", last.IpAddress); // AdminOnly 明细返回原始 IP（与事件同周期保留）
        Assert.Equal("search", last.SourceType);
        Assert.Equal("google", last.SourceDetail);
        Assert.Equal("mobile", last.DeviceType);
        Assert.Equal("safari", last.Browser);
        Assert.Equal("ios", last.Os);
        Assert.Equal("post", last.TargetType);
        Assert.Equal("a", last.TargetSlug);

        // 来源筛选
        var filtered = await GetOkAsync<AnalyticsVisitsDto>(
            "/api/admin/analytics/visits?from=2025-09-01&to=2025-09-30&path=/visits-test&source=search");
        Assert.Equal(1, filtered.Total);
        Assert.Equal(e1.EventId, Assert.Single(filtered.Items).EventId);

        // 机器人筛选（source=direct）
        var botFiltered = await GetOkAsync<AnalyticsVisitsDto>(
            "/api/admin/analytics/visits?from=2025-09-01&to=2025-09-30&path=/visits-test&source=direct");
        Assert.Equal(1, botFiltered.Total);
        Assert.True(Assert.Single(botFiltered.Items).IsBot);

        // 非法参数
        foreach (var bad in new[]
                 {
                     "/api/admin/analytics/visits?from=2025-09-01&to=2025-09-30&page=0",
                     "/api/admin/analytics/visits?from=2025-09-01&to=2025-09-30&pageSize=0",
                     "/api/admin/analytics/visits?from=2025-09-01&to=2025-09-30&pageSize=101",
                     "/api/admin/analytics/visits?from=2025-09-01&to=2025-09-30&source=unknown",
                     "/api/admin/analytics/visits?from=2025-09-01&to=2025-09-30&path=no-slash",
                 })
        {
            var (status, code, _, _) = await _api.CallAsync<object>(
                HttpMethod.Get, bad, await AdminAsync());
            Assert.True(status == HttpStatusCode.BadRequest && code == Codes.InvalidArgument,
                $"{bad} 期望 400/4001，实际 {status}/{code}");
        }
    }

    // ------------------------------------------------------------------ 权限 / 区间校验

    [Fact]
    public async Task 后台分析接口_权限矩阵_匿名401_作者403_管理员200()
    {
        var endpoints = new[]
        {
            "/api/admin/analytics/overview?from=2025-10-01&to=2025-10-02",
            "/api/admin/analytics/traffic?from=2025-10-01&to=2025-10-02",
            "/api/admin/analytics/audience?from=2025-10-01&to=2025-10-02",
            "/api/admin/analytics/search?from=2025-10-01&to=2025-10-02",
            "/api/admin/analytics/visits?from=2025-10-01&to=2025-10-02",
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
    public async Task 后台分析接口_非法日期区间返回4001()
    {
        var admin = await AdminAsync();
        foreach (var path in new[]
                 {
                     "/api/admin/analytics/overview?from=2025-06-02&to=2025-06-01",
                     "/api/admin/analytics/overview?from=2025/06/01&to=2025-06-02",
                     "/api/admin/analytics/overview?from=2024-01-01&to=2025-06-01",
                     "/api/admin/analytics/traffic?from=not-a-date",
                     "/api/admin/analytics/audience?from=2025-06-02&to=2025-06-01",
                     "/api/admin/analytics/search?from=2024-01-01&to=2025-06-01",
                     "/api/admin/analytics/visits?from=2025-06-02&to=2025-06-01",
                 })
        {
            var (status, code, _, _) = await _api.CallAsync<object>(HttpMethod.Get, path, admin);
            Assert.True(status == HttpStatusCode.BadRequest && code == Codes.InvalidArgument,
                $"{path} 期望 400/4001，实际 {status}/{code}");
        }
    }

    private async Task<string> AuthorAsync()
    {
        if (_authorToken is not null) return _authorToken;

        var admin = await AdminAsync();
        var email = $"analytics-author-{Guid.NewGuid():N}@example.com";
        const string password = "Author@12345";
        var (status, code, _, message) = await _api.CallAsync<object>(
            HttpMethod.Post, "/api/users", admin,
            new { email, password, role = "Author", authorId = (Guid?)null });
        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok,
            $"创建作者失败 {status}/{code} {message}");

        _authorToken = await _api.LoginAsync(email, password);
        return _authorToken;
    }
}
