using System.Net;
using System.Text;
using System.Text.Json;
using Blog.Application.Services.Analytics;
using Blog.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Blog.Tests.Integration;

/// <summary>
/// 匿名采集 / 退出恢复端点的端到端测试（真实管道 + 真实 PostgreSQL）。
/// 覆盖：批量与幂等、校验与私密路径、服务端权威字段、Cookie 属性、HMAC 回退、
/// 退出/恢复、机器人、来源归类、IP/离线地理（假 provider）。
/// </summary>
[Collection(BlogApiCollection.Name)]
public sealed class AnalyticsCollectTests
{
    private readonly BlogApiFixture _fixture;
    private readonly HttpClient _http;

    public AnalyticsCollectTests(BlogApiFixture fixture)
    {
        _fixture = fixture;
        _http = AnalyticsTestSupport.CreateRawClient(fixture);
    }

    private static List<string> SetCookies(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values) ? values.ToList() : [];

    private static string NoStore(HttpResponseMessage response) =>
        response.Headers.CacheControl?.ToString() ?? string.Empty;

    private static async Task AssertNoStoreAsync(HttpResponseMessage response) =>
        Assert.Contains("no-store", NoStore(response), StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ 访客 Cookie / HMAC 回退

    [Fact]
    public async Task 采集_无Cookie首访_按当日HMAC派生访客并签发180天HttpOnlyCookie()
    {
        var eventId = Guid.NewGuid();
        var viewId = Guid.NewGuid();
        var response = await AnalyticsTestSupport.PostCollectAsync(
            _http,
            AnalyticsTestSupport.Json(AnalyticsTestSupport.PageView(eventId, viewId: viewId)),
            xff: FakeIpGeoLocator.ChinaIp);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await AssertNoStoreAsync(response);
        var (_, code, data, _) = await AnalyticsTestSupport.ReadResponseAsync(response);
        Assert.Equal(0, code);
        Assert.Equal(1, data.GetProperty("accepted").GetInt32());
        Assert.Equal(0, data.GetProperty("rejected").GetInt32());

        var cookies = SetCookies(response);
        var visitorCookie = Assert.Single(cookies, c => c.StartsWith("blog_vid=", StringComparison.Ordinal));
        var rawValue = visitorCookie.Split(';')[0]["blog_vid=".Length..];
        Assert.True(Guid.TryParse(rawValue, out var cookieVisitorId), $"blog_vid 应为 UUID：{visitorCookie}");

        var lower = visitorCookie.ToLowerInvariant();
        Assert.Contains("httponly", lower);
        Assert.Contains("samesite=lax", lower);
        Assert.Contains("path=/", lower);
        Assert.Contains($"max-age={180 * 24 * 3600}", lower);
        // 开发环境走 HTTP，不应带 Secure
        Assert.DoesNotContain("secure", lower);

        var stored = await AnalyticsTestSupport.FindEventAsync(_fixture, eventId);
        Assert.NotNull(stored);
        Assert.Equal(cookieVisitorId, stored!.VisitorId);
        Assert.Equal(FakeIpGeoLocator.ChinaIp, stored.IpAddress);
        Assert.Equal("中国", stored.Country);
        Assert.Equal("广东省", stored.Region);
        Assert.Equal("深圳市", stored.City);
        Assert.False(stored.IsBot);
        Assert.Equal("desktop", stored.DeviceType);
        Assert.Equal("chrome", stored.Browser);
        Assert.Equal("windows", stored.Os);
        Assert.Equal("direct", stored.SourceType);
        Assert.Null(stored.SourceDetail);
        Assert.Null(stored.ClientAt); // 未传 clientAt 时保持为空

        // 无 Cookie 回退必须等于当日 HMAC(secret, 规范化 IP + UA + 本地日期)
        var generator = new VisitorIdGenerator(AnalyticsTestSupport.GetOptions(_fixture));
        var expected = generator.CreateFallback(
            FakeIpGeoLocator.ChinaIp, AnalyticsTestSupport.ChromeUa, stored.OccurredAt);
        Assert.Equal(expected, stored.VisitorId);
        Assert.Equal(cookieVisitorId, expected);
    }

    [Fact]
    public async Task 采集_已有合法blog_vid_使用Cookie值且不重发Cookie()
    {
        var visitorId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var response = await AnalyticsTestSupport.PostCollectAsync(
            _http,
            AnalyticsTestSupport.Json(AnalyticsTestSupport.PageView(eventId)),
            cookie: $"blog_vid={visitorId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await AnalyticsTestSupport.FindEventAsync(_fixture, eventId);
        Assert.NotNull(stored);
        Assert.Equal(visitorId, stored!.VisitorId);
        Assert.DoesNotContain(SetCookies(response), c => c.StartsWith("blog_vid=", StringComparison.Ordinal));

        // 非法的 blog_vid 视为无 Cookie：走 HMAC 回退并重新签发
        var badEventId = Guid.NewGuid();
        var second = await AnalyticsTestSupport.PostCollectAsync(
            _http,
            AnalyticsTestSupport.Json(AnalyticsTestSupport.PageView(badEventId)),
            cookie: "blog_vid=not-a-uuid",
            xff: FakeIpGeoLocator.ChinaIp);
        Assert.Contains(SetCookies(second), c => c.StartsWith("blog_vid=", StringComparison.Ordinal));
        var storedSecond = await AnalyticsTestSupport.FindEventAsync(_fixture, badEventId);
        Assert.NotNull(storedSecond);
        Assert.NotEqual(badEventId, storedSecond!.VisitorId);
    }

    // ------------------------------------------------------------------ 批量 / 幂等 / 校验

    [Fact]
    public async Task 采集_批内重复与数据库已存在事件均按幂等成功处理()
    {
        var eventId = Guid.NewGuid();
        var viewId = Guid.NewGuid();
        var eventJson = AnalyticsTestSupport.PageView(eventId, viewId: viewId);

        var first = await AnalyticsTestSupport.PostCollectAsync(
            _http, AnalyticsTestSupport.Json(eventJson, eventJson));
        var (_, code, data, _) = await AnalyticsTestSupport.ReadResponseAsync(first);
        Assert.Equal(0, code);
        Assert.Equal(2, data.GetProperty("accepted").GetInt32());
        Assert.Equal(0, data.GetProperty("rejected").GetInt32());

        var count = await AnalyticsTestSupport.WithDbAsync(_fixture, async db =>
            await db.AnalyticsEvents.CountAsync(e => e.EventId == eventId));
        Assert.Equal(1, count);

        // 换个新请求重发同一 eventId：仍然 accepted（幂等成功），但不重复写库
        var second = await AnalyticsTestSupport.PostCollectAsync(_http, AnalyticsTestSupport.Json(eventJson));
        var (_, code2, data2, _) = await AnalyticsTestSupport.ReadResponseAsync(second);
        Assert.Equal(0, code2);
        Assert.Equal(1, data2.GetProperty("accepted").GetInt32());
        Assert.Equal(0, data2.GetProperty("rejected").GetInt32());

        var count2 = await AnalyticsTestSupport.WithDbAsync(_fixture, async db =>
            await db.AnalyticsEvents.CountAsync(e => e.EventId == eventId));
        Assert.Equal(1, count2);
    }

    [Fact]
    public async Task 采集_单条坏事件只计rejected_不影响同批有效事件()
    {
        var validId = Guid.NewGuid();
        var unknownTypeId = Guid.NewGuid();
        var privatePathId = Guid.NewGuid();
        var longRouteId = Guid.NewGuid();

        var events = new List<object>
        {
            AnalyticsTestSupport.PageView(validId, viewId: Guid.NewGuid()),
            new Dictionary<string, object?>
            {
                ["eventId"] = unknownTypeId,
                ["eventType"] = "click_everything",
                ["path"] = "/post/x",
            },
            AnalyticsTestSupport.PageView(privatePathId, path: "/admin/users", viewId: Guid.NewGuid()),
            new Dictionary<string, object?>
            {
                ["eventId"] = longRouteId,
                ["eventType"] = AnalyticsEventTypes.PageView,
                ["viewId"] = Guid.NewGuid(),
                ["routeName"] = new string('r', 51),
                ["targetType"] = "home",
                ["path"] = "/",
            },
            new Dictionary<string, object?> { ["eventId"] = "not-a-uuid", ["eventType"] = "page_view", ["path"] = "/" },
        };

        var response = await AnalyticsTestSupport.PostCollectAsync(_http, AnalyticsTestSupport.Json(events.ToArray()));
        var (_, code, data, _) = await AnalyticsTestSupport.ReadResponseAsync(response);
        Assert.Equal(0, code);
        Assert.Equal(1, data.GetProperty("accepted").GetInt32());
        Assert.Equal(4, data.GetProperty("rejected").GetInt32());

        var stored = await AnalyticsTestSupport.FindEventsAsync(
            _fixture, validId, unknownTypeId, privatePathId, longRouteId);
        var only = Assert.Single(stored);
        Assert.Equal(validId, only.EventId);
    }

    [Fact]
    public async Task 采集_拒绝私密路径且不落库()
    {
        var privatePaths = new[]
        {
            "/admin",
            "/admin/users",
            "/me/profile",
            "/login",
            "/auth/callback",
            "/api/posts",
        };
        var ids = privatePaths.Select(_ => Guid.NewGuid()).ToList();
        var publicId = Guid.NewGuid();
        var events = privatePaths
            .Select((path, index) => AnalyticsTestSupport.PageView(ids[index], path: path, viewId: Guid.NewGuid()))
            .Append(AnalyticsTestSupport.PageView(publicId, path: "/post/administrator-ok", viewId: Guid.NewGuid(),
                targetSlug: "administrator-ok"))
            .ToArray();

        var response = await AnalyticsTestSupport.PostCollectAsync(_http, AnalyticsTestSupport.Json(events));
        var (_, code, data, _) = await AnalyticsTestSupport.ReadResponseAsync(response);
        Assert.Equal(0, code);
        Assert.Equal(1, data.GetProperty("accepted").GetInt32());
        Assert.Equal(privatePaths.Length, data.GetProperty("rejected").GetInt32());

        var storedIds = await AnalyticsTestSupport.FindEventsAsync(_fixture, ids.Append(publicId).ToArray());
        var only = Assert.Single(storedIds);
        Assert.Equal(publicId, only.EventId);
        Assert.Equal("/post/administrator-ok", only.Path);
    }

    [Fact]
    public async Task 采集_path的query与fragment被规范化丢弃()
    {
        var eventId = Guid.NewGuid();
        var response = await AnalyticsTestSupport.PostCollectAsync(
            _http,
            AnalyticsTestSupport.Json(AnalyticsTestSupport.PageView(
                eventId, path: "/post/hello-world?utm_source=evil#frag", viewId: Guid.NewGuid())));
        var (_, code, _, _) = await AnalyticsTestSupport.ReadResponseAsync(response);
        Assert.Equal(0, code);

        var stored = await AnalyticsTestSupport.FindEventAsync(_fixture, eventId);
        Assert.NotNull(stored);
        Assert.Equal("/post/hello-world", stored!.Path);
    }

    [Fact]
    public async Task 采集_请求体与批量上限校验()
    {
        // 空数组
        var empty = await AnalyticsTestSupport.PostCollectAsync(_http, "{\"events\":[]}");
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(4001, (await AnalyticsTestSupport.ReadResponseAsync(empty)).Code);

        // 超过 20 条
        var many = Enumerable.Range(0, 21)
            .Select(_ => AnalyticsTestSupport.PageView(Guid.NewGuid(), viewId: Guid.NewGuid()))
            .ToArray();
        var tooMany = await AnalyticsTestSupport.PostCollectAsync(_http, AnalyticsTestSupport.Json(many));
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Equal(4001, (await AnalyticsTestSupport.ReadResponseAsync(tooMany)).Code);

        // 非 JSON Content-Type
        var wrongType = await _http.PostAsync("/api/analytics/collect",
            new StringContent("{\"events\":[]}", Encoding.UTF8, "text/plain"));
        Assert.Equal(HttpStatusCode.BadRequest, wrongType.StatusCode);
        Assert.Equal(4001, (await AnalyticsTestSupport.ReadResponseAsync(wrongType)).Code);

        // 坏 JSON
        var badJson = await AnalyticsTestSupport.PostCollectAsync(_http, "{not json");
        Assert.Equal(HttpStatusCode.BadRequest, badJson.StatusCode);
        Assert.Equal(4001, (await AnalyticsTestSupport.ReadResponseAsync(badJson)).Code);

        // 缺 events
        var missing = await AnalyticsTestSupport.PostCollectAsync(_http, "{\"foo\":1}");
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(4001, (await AnalyticsTestSupport.ReadResponseAsync(missing)).Code);

        // 请求体超过 32KB → 413 / 4130
        var padded = AnalyticsTestSupport.PageView(Guid.NewGuid(), viewId: Guid.NewGuid());
        var dict = (Dictionary<string, object?>)padded;
        dict["pad"] = new string('x', 40_000);
        var tooLarge = await AnalyticsTestSupport.PostCollectAsync(_http, AnalyticsTestSupport.Json(dict));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
        Assert.Equal(4130, (await AnalyticsTestSupport.ReadResponseAsync(tooLarge)).Code);
    }

    // ------------------------------------------------------------------ 服务端权威字段

    [Fact]
    public async Task 采集_客户端伪造的服务端字段被忽略()
    {
        var eventId = Guid.NewGuid();
        var forgedVisitorId = Guid.NewGuid();
        var payload = new Dictionary<string, object?>
        {
            ["eventId"] = eventId,
            ["eventType"] = AnalyticsEventTypes.PageView,
            ["viewId"] = Guid.NewGuid(),
            ["routeName"] = "home",
            ["targetType"] = "home",
            ["path"] = "/",
            // 以下都是服务端权威字段，客户端伪造必须被忽略
            ["visitorId"] = forgedVisitorId,
            ["occurredAt"] = "2000-01-01T00:00:00Z",
            ["ipAddress"] = "1.2.3.4",
            ["isBot"] = true,
            ["sourceType"] = "campaign",
            ["sourceDetail"] = "forged",
            ["country"] = "火星",
            ["region"] = "奥林匹斯",
            ["city"] = "伪造市",
            ["deviceType"] = "mobile",
            ["browser"] = "safari",
            ["os"] = "ios",
            ["userId"] = Guid.NewGuid(),
            ["sessionId"] = Guid.NewGuid(),
            ["ipHash"] = "forged-hash",
        };

        var before = DateTimeOffset.UtcNow.AddSeconds(-5);
        var response = await AnalyticsTestSupport.PostCollectAsync(
            _http, AnalyticsTestSupport.Json(payload), xff: FakeIpGeoLocator.ChinaIp);
        var after = DateTimeOffset.UtcNow.AddSeconds(5);
        var (_, code, data, _) = await AnalyticsTestSupport.ReadResponseAsync(response);
        Assert.Equal(0, code);
        Assert.Equal(1, data.GetProperty("accepted").GetInt32());

        var stored = await AnalyticsTestSupport.FindEventAsync(_fixture, eventId);
        Assert.NotNull(stored);
        Assert.NotEqual(forgedVisitorId, stored!.VisitorId);
        Assert.InRange(stored.OccurredAt, before, after);
        Assert.Equal(FakeIpGeoLocator.ChinaIp, stored.IpAddress);
        Assert.False(stored.IsBot);
        Assert.Equal("direct", stored.SourceType);
        Assert.Null(stored.SourceDetail);
        Assert.Equal("中国", stored.Country);
        Assert.Equal("广东省", stored.Region);
        Assert.Equal("深圳市", stored.City);
        Assert.Equal("desktop", stored.DeviceType);
        Assert.Equal("chrome", stored.Browser);
        Assert.Equal("windows", stored.Os);
    }

    [Fact]
    public async Task 采集_UA解析与机器人过滤()
    {
        var curlId = Guid.NewGuid();
        var noUaId = Guid.NewGuid();
        var mobileId = Guid.NewGuid();

        var first = await AnalyticsTestSupport.PostCollectAsync(
            _http, AnalyticsTestSupport.Json(AnalyticsTestSupport.PageView(curlId)),
            userAgent: AnalyticsTestSupport.BotUa);
        Assert.Equal(0, (await AnalyticsTestSupport.ReadResponseAsync(first)).Code);

        var second = await AnalyticsTestSupport.PostCollectAsync(
            _http, AnalyticsTestSupport.Json(AnalyticsTestSupport.PageView(noUaId)), userAgent: null);
        Assert.Equal(0, (await AnalyticsTestSupport.ReadResponseAsync(second)).Code);

        // 移动端 UA
        const string iphoneUa =
            "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1";
        var third = await AnalyticsTestSupport.PostCollectAsync(
            _http, AnalyticsTestSupport.Json(AnalyticsTestSupport.PageView(mobileId)), userAgent: iphoneUa);
        Assert.Equal(0, (await AnalyticsTestSupport.ReadResponseAsync(third)).Code);

        var events = await AnalyticsTestSupport.FindEventsAsync(_fixture, curlId, noUaId, mobileId);
        var byId = events.ToDictionary(e => e.EventId);
        Assert.True(byId[curlId].IsBot);
        Assert.Equal("bot", byId[curlId].DeviceType);
        Assert.Equal("curl", byId[curlId].Browser);
        Assert.True(byId[noUaId].IsBot);
        Assert.Equal("bot", byId[noUaId].DeviceType);
        Assert.False(byId[mobileId].IsBot);
        Assert.Equal("mobile", byId[mobileId].DeviceType);
        Assert.Equal("safari", byId[mobileId].Browser);
        Assert.Equal("ios", byId[mobileId].Os);
    }

    [Fact]
    public async Task 采集_来源归类与referrer清洗()
    {
        var googleId = Guid.NewGuid();
        var campaignId = Guid.NewGuid();
        var internalId = Guid.NewGuid();
        var socialId = Guid.NewGuid();
        var referralId = Guid.NewGuid();
        var directId = Guid.NewGuid();

        var googleUa = AnalyticsTestSupport.PageView(
            googleId, viewId: Guid.NewGuid(),
            referrer: "https://www.google.com/search?q=secret-token&utm=1#frag");
        var campaign = AnalyticsTestSupport.PageView(
            campaignId, viewId: Guid.NewGuid(),
            referrer: "https://news.example.com/article?token=should-not-store",
            utm: new Dictionary<string, object?>
            {
                ["source"] = "Newsletter",
                ["medium"] = "Email",
                ["campaign"] = "Spring",
            });
        var internalEvent = AnalyticsTestSupport.PageView(
            internalId, viewId: Guid.NewGuid(),
            referrer: "https://www.kkynet.site/post/abc?q=1#x");
        var social = AnalyticsTestSupport.PageView(
            socialId, viewId: Guid.NewGuid(), referrer: "https://github.com/whyitsy");
        var referral = AnalyticsTestSupport.PageView(
            referralId, viewId: Guid.NewGuid(), referrer: "https://example.org/page?secret=1");
        var direct = AnalyticsTestSupport.PageView(directId, viewId: Guid.NewGuid());

        var response = await AnalyticsTestSupport.PostCollectAsync(
            _http, AnalyticsTestSupport.Json(googleUa, campaign, internalEvent, social, referral, direct));
        var (_, code, data, _) = await AnalyticsTestSupport.ReadResponseAsync(response);
        Assert.Equal(0, code);
        Assert.Equal(6, data.GetProperty("accepted").GetInt32());

        var stored = (await AnalyticsTestSupport.FindEventsAsync(
            _fixture, googleId, campaignId, internalId, socialId, referralId, directId))
            .ToDictionary(e => e.EventId);

        var google = stored[googleId];
        Assert.Equal("search", google.SourceType);
        Assert.Equal("google", google.SourceDetail);
        Assert.Equal("google.com", google.ReferrerHost);
        Assert.Equal("/search", google.ReferrerUrl);

        var campaignEvent = stored[campaignId];
        Assert.Equal("campaign", campaignEvent.SourceType);
        Assert.Equal("newsletter", campaignEvent.SourceDetail);
        Assert.Equal("newsletter", campaignEvent.UtmSource);
        Assert.Equal("email", campaignEvent.UtmMedium);
        Assert.Equal("Spring", campaignEvent.UtmCampaign);
        Assert.Equal("news.example.com", campaignEvent.ReferrerHost);
        Assert.Equal("/article", campaignEvent.ReferrerUrl);
        Assert.DoesNotContain("token", campaignEvent.ReferrerUrl ?? string.Empty);

        var internalEventStored = stored[internalId];
        Assert.Equal("internal", internalEventStored.SourceType);
        Assert.Equal("kkynet.site", internalEventStored.ReferrerHost);
        Assert.Equal("/post/abc", internalEventStored.ReferrerUrl);

        var socialEvent = stored[socialId];
        Assert.Equal("social", socialEvent.SourceType);
        Assert.Equal("github", socialEvent.SourceDetail);
        Assert.Equal("github.com", socialEvent.ReferrerHost);

        var referralEvent = stored[referralId];
        Assert.Equal("referral", referralEvent.SourceType);
        Assert.Equal("example.org", referralEvent.SourceDetail);
        Assert.Equal("/page", referralEvent.ReferrerUrl);

        var directEvent = stored[directId];
        Assert.Equal("direct", directEvent.SourceType);
        Assert.Null(directEvent.SourceDetail);
        Assert.Null(directEvent.ReferrerHost);
    }

    // ------------------------------------------------------------------ 退出 / 恢复

    [Fact]
    public async Task 退出与恢复_写入与清除Cookie_并对采集拒收()
    {
        var visitorId = Guid.NewGuid();
        var optOutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/analytics/optout");
        optOutRequest.Headers.TryAddWithoutValidation("Cookie", $"blog_vid={visitorId}");
        var optOut = await _http.SendAsync(optOutRequest);

        Assert.Equal(HttpStatusCode.OK, optOut.StatusCode);
        await AssertNoStoreAsync(optOut);
        var (_, optOutCode, _, _) = await AnalyticsTestSupport.ReadResponseAsync(optOut);
        Assert.Equal(0, optOutCode);

        var optOutCookies = SetCookies(optOut);
        var optOutCookie = Assert.Single(optOutCookies, c => c.StartsWith("blog_optout=", StringComparison.Ordinal));
        var optOutLower = optOutCookie.ToLowerInvariant();
        Assert.StartsWith("blog_optout=1", optOutLower);
        Assert.Contains("httponly", optOutLower);
        Assert.Contains("samesite=lax", optOutLower);
        Assert.Contains("path=/", optOutLower);
        Assert.Contains($"max-age={365 * 24 * 3600}", optOutLower);

        // 清除 blog_vid：空值 + 过期
        var deletedVisitor = Assert.Single(optOutCookies, c => c.StartsWith("blog_vid=", StringComparison.Ordinal));
        Assert.StartsWith("blog_vid=;", deletedVisitor);
        var deletedLower = deletedVisitor.ToLowerInvariant();
        Assert.True(deletedLower.Contains("expires=thu, 01 jan 1970") || deletedLower.Contains("max-age=0"),
            $"blog_vid 应被过期清除：{deletedVisitor}");

        // 带 blog_optout 的采集被拒收（不写库、不签发 blog_vid、按空结果 200 返回）
        var blockedId = Guid.NewGuid();
        var blocked = await AnalyticsTestSupport.PostCollectAsync(
            _http,
            AnalyticsTestSupport.Json(AnalyticsTestSupport.PageView(blockedId)),
            cookie: $"blog_optout=1; blog_vid={visitorId}");
        Assert.Equal(HttpStatusCode.OK, blocked.StatusCode);
        await AssertNoStoreAsync(blocked);
        var (_, blockedCode, blockedData, _) = await AnalyticsTestSupport.ReadResponseAsync(blocked);
        Assert.Equal(0, blockedCode);
        Assert.Equal(0, blockedData.GetProperty("accepted").GetInt32());
        Assert.Equal(0, blockedData.GetProperty("rejected").GetInt32());
        Assert.Null(await AnalyticsTestSupport.FindEventAsync(_fixture, blockedId));
        Assert.DoesNotContain(SetCookies(blocked), c => c.StartsWith("blog_vid=", StringComparison.Ordinal));

        // 恢复：清除 blog_optout
        var optInRequest = new HttpRequestMessage(HttpMethod.Post, "/api/analytics/optin");
        optInRequest.Headers.TryAddWithoutValidation("Cookie", "blog_optout=1");
        var optIn = await _http.SendAsync(optInRequest);
        Assert.Equal(HttpStatusCode.OK, optIn.StatusCode);
        await AssertNoStoreAsync(optIn);
        Assert.Equal(0, (await AnalyticsTestSupport.ReadResponseAsync(optIn)).Code);
        var optInCookie = Assert.Single(SetCookies(optIn), c => c.StartsWith("blog_optout=", StringComparison.Ordinal));
        Assert.StartsWith("blog_optout=;", optInCookie);
        Assert.True(optInCookie.ToLowerInvariant().Contains("expires=thu, 01 jan 1970") ||
                    optInCookie.ToLowerInvariant().Contains("max-age=0"), $"blog_optout 应被过期清除：{optInCookie}");

        // 恢复后可重新采集，并重新签发 blog_vid
        var resumedId = Guid.NewGuid();
        var resumed = await AnalyticsTestSupport.PostCollectAsync(
            _http, AnalyticsTestSupport.Json(AnalyticsTestSupport.PageView(resumedId)), xff: FakeIpGeoLocator.ChinaIp);
        var (_, resumedCode, resumedData, _) = await AnalyticsTestSupport.ReadResponseAsync(resumed);
        Assert.Equal(0, resumedCode);
        Assert.Equal(1, resumedData.GetProperty("accepted").GetInt32());
        Assert.Contains(SetCookies(resumed), c => c.StartsWith("blog_vid=", StringComparison.Ordinal));
        Assert.NotNull(await AnalyticsTestSupport.FindEventAsync(_fixture, resumedId));
    }

    // ------------------------------------------------------------------ search / click 载荷

    [Fact]
    public async Task 采集_search与page_leave载荷进入对应列与Properties白名单()
    {
        var searchId = Guid.NewGuid();
        var postId = Guid.NewGuid();
        var submitId = Guid.NewGuid();
        var clickId = Guid.NewGuid();
        var leaveId = Guid.NewGuid();
        var viewId = Guid.NewGuid();

        var leave = AnalyticsTestSupport.PageLeave(leaveId, viewId, 15000, 60);
        var click = AnalyticsTestSupport.SearchResultClick(clickId, searchId, postId, position: 2);
        var submit = AnalyticsTestSupport.SearchSubmit(submitId, searchId, "  Vue 3  ", 5);

        // 带未知属性应被丢弃（而不是整条拒绝）
        var submitDict = (Dictionary<string, object?>)submit;
        submitDict["properties"] = new Dictionary<string, object?> { ["email"] = "a@b.com", ["unknown"] = 1 };

        var response = await AnalyticsTestSupport.PostCollectAsync(
            _http, AnalyticsTestSupport.Json(leave, click, submit));
        var (_, code, data, _) = await AnalyticsTestSupport.ReadResponseAsync(response);
        Assert.Equal(0, code);
        Assert.Equal(3, data.GetProperty("accepted").GetInt32());
        Assert.Equal(0, data.GetProperty("rejected").GetInt32());

        var events = await AnalyticsTestSupport.FindEventsAsync(_fixture, submitId, clickId, leaveId);
        var byId = events.ToDictionary(e => e.EventId);

        var submitEvent = byId[submitId];
        Assert.Equal(searchId, submitEvent.SearchId);
        Assert.Equal(postId, byId[clickId].TargetId);
        Assert.Equal("post", byId[clickId].TargetType);
        Assert.Equal(searchId, byId[clickId].SearchId);
        using var submitProps = JsonDocument.Parse(submitEvent.Properties!);
        Assert.Equal("Vue 3", submitProps.RootElement.GetProperty("query").GetString());
        Assert.Equal(5, submitProps.RootElement.GetProperty("resultCount").GetInt32());
        Assert.False(submitProps.RootElement.TryGetProperty("email", out _));
        Assert.False(submitProps.RootElement.TryGetProperty("unknown", out _));

        using var clickProps = JsonDocument.Parse(byId[clickId].Properties!);
        Assert.Equal(2, clickProps.RootElement.GetProperty("position").GetInt32());

        var leaveEvent = byId[leaveId];
        Assert.Equal(15000, leaveEvent.DwellMs);
        Assert.Equal((short)60, leaveEvent.MaxScrollPercent);
    }
}
