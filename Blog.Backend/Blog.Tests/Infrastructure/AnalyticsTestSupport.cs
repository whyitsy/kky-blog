using System.Text;
using System.Text.Json;
using Blog.Application.Interfaces;
using Blog.Application.Services.Analytics;
using Blog.Domain.Entities;
using Blog.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.Tests.Infrastructure;

/// <summary>匿名分析测试的公共小工具：请求构造、固定 UA/事件、直接播种事件。</summary>
public static class AnalyticsTestSupport
{
    public const string ChromeUa =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

    public const string BotUa = "curl/8.5.0";

    /// <summary>不自动处理 Cookie 的客户端：便于直接断言/手工发送 Set-Cookie。</summary>
    public static HttpClient CreateRawClient(BlogApiFixture fixture) =>
        fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    public static string Json(params object[] events) =>
        JsonSerializer.Serialize(new { events });

    public static async Task<HttpResponseMessage> PostCollectAsync(
        HttpClient client,
        string json,
        string? cookie = null,
        string? xff = null,
        string? userAgent = ChromeUa)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/analytics/collect")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        if (cookie is not null)
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        if (xff is not null)
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", xff);
        if (userAgent is not null)
            request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        return await client.SendAsync(request);
    }

    public static async Task<(int Status, int Code, JsonElement Data, string Message)> ReadResponseAsync(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        var code = root.TryGetProperty("code", out var c) ? c.GetInt32() : -1;
        var message = root.TryGetProperty("message", out var m) ? m.GetString() ?? string.Empty : string.Empty;
        var data = root.TryGetProperty("data", out var d) ? d.Clone() : default;
        return ((int)response.StatusCode, code, data, message);
    }

    public static object PageView(
        Guid eventId,
        string path = "/post/hello-world",
        Guid? viewId = null,
        Guid? targetId = null,
        string? targetSlug = "hello-world",
        string targetType = "post",
        string routeName = "post-detail",
        string? referrer = null,
        object? utm = null)
    {
        var dict = new Dictionary<string, object?>
        {
            ["eventId"] = eventId,
            ["eventType"] = AnalyticsEventTypes.PageView,
            ["viewId"] = viewId ?? Guid.NewGuid(),
            ["routeName"] = routeName,
            ["targetType"] = targetType,
            ["targetId"] = targetId,
            ["targetSlug"] = targetSlug,
            ["path"] = path,
        };
        if (referrer is not null) dict["referrer"] = referrer;
        if (utm is not null) dict["utm"] = utm;
        return dict;
    }

    public static object PageLeave(Guid eventId, Guid viewId, int dwellMs, int maxScrollPercent) =>
        new Dictionary<string, object?>
        {
            ["eventId"] = eventId,
            ["eventType"] = AnalyticsEventTypes.PageLeave,
            ["viewId"] = viewId,
            ["dwellMs"] = dwellMs,
            ["maxScrollPercent"] = maxScrollPercent,
        };

    public static object SearchSubmit(Guid eventId, Guid searchId, string query, int resultCount, string? path = "/posts") =>
        new Dictionary<string, object?>
        {
            ["eventId"] = eventId,
            ["eventType"] = AnalyticsEventTypes.SearchSubmit,
            ["searchId"] = searchId,
            ["query"] = query,
            ["resultCount"] = resultCount,
            ["path"] = path,
        };

    public static object SearchResultClick(Guid eventId, Guid searchId, Guid postId, int? position = null)
    {
        var dict = new Dictionary<string, object?>
        {
            ["eventId"] = eventId,
            ["eventType"] = AnalyticsEventTypes.SearchResultClick,
            ["searchId"] = searchId,
            ["postId"] = postId,
            ["path"] = "/posts",
        };
        if (position is not null) dict["position"] = position;
        return dict;
    }

    /// <summary>直接向数据库播种事件（聚合口径测试用固定时间/字段）。</summary>
    public static async Task SeedAsync(BlogApiFixture fixture, params AnalyticsEvent[] events)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        db.AnalyticsEvents.AddRange(events);
        await db.SaveChangesAsync();
    }

    public static async Task<T> WithDbAsync<T>(BlogApiFixture fixture, Func<BlogDbContext, Task<T>> action)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        return await action(db);
    }

    public static async Task<AnalyticsEvent?> FindEventAsync(BlogApiFixture fixture, Guid eventId)
    {
        return await WithDbAsync(fixture, async db =>
            await db.AnalyticsEvents.FirstOrDefaultAsync(e => e.EventId == eventId));
    }

    public static async Task<List<AnalyticsEvent>> FindEventsAsync(BlogApiFixture fixture, params Guid[] eventIds)
    {
        var ids = eventIds.ToList();
        return await WithDbAsync(fixture, async db => await db.AnalyticsEvents
            .Where(e => ids.Contains(e.EventId))
            .ToListAsync());
    }

    public static AnalyticsOptions GetOptions(BlogApiFixture fixture) =>
        fixture.Factory.Services.GetRequiredService<AnalyticsOptions>();

    public static TimeProvider GetTimeProvider(BlogApiFixture fixture) =>
        fixture.Factory.Services.GetRequiredService<TimeProvider>();

    public static AnalyticsEvent MakeEvent(
        string eventType,
        DateTimeOffset occurredAt,
        Guid? visitorId = null,
        Guid? viewId = null,
        string? path = "/post/test",
        string? targetType = null,
        Guid? targetId = null,
        string? targetSlug = null,
        bool isBot = false,
        string sourceType = "direct",
        string? sourceDetail = null,
        string? referrerHost = null,
        string? referrerUrl = null,
        int? dwellMs = null,
        short? maxScrollPercent = null,
        Guid? searchId = null,
        string? properties = null,
        string? ipAddress = null,
        string? country = null,
        string? region = null,
        string? city = null,
        string deviceType = "desktop",
        string browser = "chrome",
        string os = "windows",
        string routeName = "test",
        string? utmSource = null,
        string? utmMedium = null,
        string? utmCampaign = null)
    {
        return new AnalyticsEvent
        {
            EventId = Guid.NewGuid(),
            EventType = eventType,
            OccurredAt = occurredAt.ToUniversalTime(),
            ViewId = viewId,
            VisitorId = visitorId ?? Guid.NewGuid(),
            RouteName = routeName,
            TargetType = targetType,
            TargetId = targetId,
            TargetSlug = targetSlug,
            Path = path,
            SearchId = searchId,
            SourceType = sourceType,
            SourceDetail = sourceDetail,
            ReferrerHost = referrerHost,
            ReferrerUrl = referrerUrl,
            UtmSource = utmSource,
            UtmMedium = utmMedium,
            UtmCampaign = utmCampaign,
            DeviceType = deviceType,
            Browser = browser,
            Os = os,
            IsBot = isBot,
            IpAddress = ipAddress,
            Country = country,
            Region = region,
            City = city,
            DwellMs = dwellMs,
            MaxScrollPercent = maxScrollPercent,
            Properties = properties,
        };
    }

    /// <summary>创建一篇真实文章用于 Top 文章标题 JOIN；返回其 Id。</summary>
    public static async Task<Guid> SeedPostAsync(BlogApiFixture fixture, string title)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var post = new Post(title, "content", "summary", null, null, string.Empty, publishNow: true);
        // SEO 合并后 Posts.Slug 为 NOT NULL + 唯一索引；绕过应用服务直接播种时必须像生产一样写入 slug。
        post.UpdateSlug(Blog.Application.Common.SlugRules.Fallback(Blog.Application.Common.SlugRules.PostFallbackPrefix, post.Id));
        db.Posts.Add(post);
        await db.SaveChangesAsync();
        return post.Id;
    }

    /// <summary>把站点时区（Asia/Shanghai）的本地时间转为 UTC（测试构造固定事件用；上海无夏令时）</summary>
    public static DateTimeOffset Local(int year, int month, int day, int hour = 0, int minute = 0, int second = 0) =>
        new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.FromHours(8)).ToUniversalTime();
}
