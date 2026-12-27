using System.Text.Json;
using Blog.Application.Interfaces;
using Blog.Application.Services.Analytics;

namespace Blog.Tests.Unit;

public sealed class AnalyticsEventPayloadParserTests
{
    private static readonly AnalyticsOptions Options = new();

    private static (bool Ok, ParsedAnalyticsEvent? Event, string Error) Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var ok = AnalyticsEventPayloadParser.TryParse(document.RootElement, Options, out var parsed, out var error);
        return (ok, parsed, error);
    }

    private static string PageView(string extra = "") =>
        $$"""
        {
          "eventId": "{{Guid.NewGuid()}}",
          "eventType": "page_view",
          "viewId": "{{Guid.NewGuid()}}",
          "routeName": "post-detail",
          "targetType": "post",
          "targetId": "{{Guid.NewGuid()}}",
          "targetSlug": "hello-world",
          "path": "/post/hello-world"
          {{extra}}
        }
        """;

    [Fact]
    public void 合法page_view通过并忽略客户端伪造的服务端字段()
    {
        var (ok, parsed, error) = Parse(PageView(
            ",\"visitorId\":\"" + Guid.NewGuid() + "\",\"ipAddress\":\"1.2.3.4\",\"isBot\":true," +
            "\"occurredAt\":\"2000-01-01T00:00:00Z\",\"country\":\"火星\",\"userId\":\"" + Guid.NewGuid() + "\""));

        Assert.True(ok, error);
        Assert.NotNull(parsed);
        Assert.Equal("page_view", parsed!.EventType);
        Assert.Equal("/post/hello-world", parsed.Path);
        Assert.Equal("post", parsed.TargetType);
        Assert.Equal("hello-world", parsed.TargetSlug);
        Assert.Equal("post-detail", parsed.RouteName);
        Assert.NotEqual(Guid.Empty, parsed.ViewId!.Value);
    }

    [Fact]
    public void 非对象事件被拒绝()
    {
        Assert.False(Parse("[]").Ok);
        Assert.False(Parse("\"page_view\"").Ok);
        Assert.False(Parse("null").Ok);
    }

    [Theory]
    [InlineData("\"eventId\":\"not-a-uuid\"", "eventId_invalid")]
    [InlineData("\"eventId\":\"00000000-0000-0000-0000-000000000000\"", "eventId_invalid")]
    public void 非法eventId被拒绝(string field, string expectedError)
    {
        var json = $$"""{ {{field}}, "eventType": "page_view", "viewId": "{{Guid.NewGuid()}}", "path": "/" }""";
        var (ok, _, error) = Parse(json);
        Assert.False(ok);
        Assert.Equal(expectedError, error);
    }

    [Theory]
    [InlineData("click_everything")]
    [InlineData("PAGE_VIEW")]
    [InlineData("")]
    public void 事件类型白名单拒绝未知类型(string eventType)
    {
        var json = $$"""{ "eventId": "{{Guid.NewGuid()}}", "eventType": "{{eventType}}", "path": "/" }""";
        var (ok, _, error) = Parse(json);
        if (eventType == "PAGE_VIEW")
        {
            // 大小写归一为合法类型，但 page_view 必填 viewId/path
            Assert.False(ok);
            Assert.Equal("viewId_required", error);
        }
        else
        {
            Assert.False(ok);
            Assert.Equal("eventType_not_allowed", error);
        }
    }

    [Theory]
    [InlineData("/admin")]
    [InlineData("/admin/users")]
    [InlineData("/me")]
    [InlineData("/me/profile")]
    [InlineData("/login")]
    [InlineData("/auth/callback")]
    [InlineData("/api/posts")]
    [InlineData("relative/path")]
    [InlineData("https://evil.com/post")]
    [InlineData("/post/../admin")]
    [InlineData("/post//x")]
    [InlineData("/post/with space")]
    public void 私密或非法路径被拒绝(string path)
    {
        var json = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "page_view",
              "viewId": "{{Guid.NewGuid()}}", "path": "{{path}}" }
            """;
        var (ok, _, _) = Parse(json);
        Assert.False(ok);
    }

    [Fact]
    public void 路径的query与fragment被丢弃()
    {
        var (ok, parsed, _) = Parse(PageView().Replace("/post/hello-world\"", "/post/hello-world?x=1#frag\""));
        Assert.True(ok);
        Assert.Equal("/post/hello-world", parsed!.Path);
    }

    [Fact]
    public void 前缀相似的公开路径不被误拒()
    {
        var (ok, parsed, _) = Parse(PageView().Replace("/post/hello-world", "/post/administrator-ok"));
        Assert.True(ok);
        Assert.Equal("/post/administrator-ok", parsed!.Path);
    }

    [Fact]
    public void 超长字段被拒绝()
    {
        var longRoute = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "page_view",
              "viewId": "{{Guid.NewGuid()}}", "routeName": "{{new string('r', 51)}}", "path": "/" }
            """;
        Assert.Equal("routeName_too_long", Parse(longRoute).Error);

        var longUtm = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "page_view",
              "viewId": "{{Guid.NewGuid()}}", "path": "/",
              "utm": { "source": "{{new string('x', 101)}}" } }
            """;
        Assert.Equal("utm_source_too_long", Parse(longUtm).Error);

        var longPath = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "page_view",
              "viewId": "{{Guid.NewGuid()}}", "path": "/{{new string('a', 500)}}" }
            """;
        Assert.Equal("path_length", Parse(longPath).Error);
    }

    [Fact]
    public void page_view必须带viewId和path()
    {
        var noView = $$"""{ "eventId": "{{Guid.NewGuid()}}", "eventType": "page_view", "path": "/" }""";
        Assert.Equal("viewId_required", Parse(noView).Error);

        var noPath = $$"""{ "eventId": "{{Guid.NewGuid()}}", "eventType": "page_view", "viewId": "{{Guid.NewGuid()}}" }""";
        Assert.Equal("path_required", Parse(noPath).Error);
    }

    [Fact]
    public void page_leave必须带dwell与scroll且范围合法()
    {
        var okJson = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "page_leave",
              "viewId": "{{Guid.NewGuid()}}", "dwellMs": 12000, "maxScrollPercent": 60 }
            """;
        var (ok, parsed, error) = Parse(okJson);
        Assert.True(ok, error);
        Assert.Equal(12000, parsed!.DwellMs);
        Assert.Equal((short)60, parsed.MaxScrollPercent);

        var missing = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "page_leave", "viewId": "{{Guid.NewGuid()}}" }
            """;
        Assert.Equal("dwellMs_required", Parse(missing).Error);

        var negative = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "page_leave",
              "viewId": "{{Guid.NewGuid()}}", "dwellMs": -1, "maxScrollPercent": 10 }
            """;
        Assert.Equal("dwellMs_invalid", Parse(negative).Error);

        var tooMuchScroll = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "page_leave",
              "viewId": "{{Guid.NewGuid()}}", "dwellMs": 1000, "maxScrollPercent": 101 }
            """;
        Assert.Equal("maxScrollPercent_invalid", Parse(tooMuchScroll).Error);
    }

    [Fact]
    public void search_submit必须带searchId_query_resultCount且query被清洗截断()
    {
        var searchId = Guid.NewGuid();
        var valid = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "search_submit",
              "searchId": "{{searchId}}", "query": "  Vue\t3  ", "resultCount": 5 }
            """;
        var (ok, parsed, error) = Parse(valid);
        Assert.True(ok, error);
        Assert.Equal(searchId, parsed!.SearchId);
        Assert.Equal("Vue 3", parsed.Properties["query"]);
        Assert.Equal(5, parsed.Properties["resultCount"]);

        var missingQuery = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "search_submit",
              "searchId": "{{Guid.NewGuid()}}", "resultCount": 5 }
            """;
        Assert.Equal("query_required", Parse(missingQuery).Error);

        var missingCount = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "search_submit",
              "searchId": "{{Guid.NewGuid()}}", "query": "vue" }
            """;
        Assert.Equal("resultCount_required", Parse(missingCount).Error);

        // 服务端截断搜索词到 100 字符
        var longQuery = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "search_submit",
              "searchId": "{{Guid.NewGuid()}}", "query": "{{new string('词', 150)}}", "resultCount": 1 }
            """;
        var (longOk, longParsed, _) = Parse(longQuery);
        Assert.True(longOk);
        Assert.Equal(100, ((string)longParsed!.Properties["query"]!).Length);
    }

    [Fact]
    public void Properties白名单_未知键被丢弃_已知键被校验()
    {
        var okJson = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "search_submit",
              "searchId": "{{Guid.NewGuid()}}", "query": "vue", "resultCount": 1,
              "properties": { "source": "modal", "position": 2, "email": "a@b.com", "evil": { "x": 1 } } }
            """;
        var (ok, parsed, error) = Parse(okJson);
        Assert.True(ok, error);
        Assert.True(parsed!.Properties.ContainsKey("query"));
        Assert.True(parsed.Properties.ContainsKey("resultCount"));
        Assert.True(parsed.Properties.ContainsKey("source"));
        Assert.True(parsed.Properties.ContainsKey("position"));
        Assert.False(parsed.Properties.ContainsKey("email"));
        Assert.False(parsed.Properties.ContainsKey("evil"));

        var wrongType = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "search_submit",
              "searchId": "{{Guid.NewGuid()}}", "query": "vue", "resultCount": "five" }
            """;
        Assert.Equal("resultCount_invalid", Parse(wrongType).Error);

        var negativeCount = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "search_submit",
              "searchId": "{{Guid.NewGuid()}}", "query": "vue", "resultCount": -1 }
            """;
        Assert.Equal("resultCount_invalid", Parse(negativeCount).Error);
    }

    [Fact]
    public void postId别名映射为targetId与targetType_post()
    {
        var postId = Guid.NewGuid();
        var json = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "post_click",
              "postId": "{{postId}}", "path": "/posts" }
            """;
        var (ok, parsed, error) = Parse(json);
        Assert.True(ok, error);
        Assert.Equal(postId, parsed!.TargetId);
        Assert.Equal("post", parsed.TargetType);
    }

    [Fact]
    public void outbound_click要求targetHost且只保留域名()
    {
        var missing = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "outbound_click", "path": "/post/x" }
            """;
        Assert.Equal("targetHost_required", Parse(missing).Error);

        var valid = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "outbound_click",
              "path": "/post/x", "targetHost": "https://www.Example.com/page?q=secret#frag" }
            """;
        var (ok, parsed, error) = Parse(valid);
        Assert.True(ok, error);
        Assert.Equal("example.com", parsed!.Properties["targetHost"]);
        Assert.Equal("/post/x", parsed.Properties["fromPath"]);
    }

    [Fact]
    public void web_vitals要求metric与value()
    {
        var valid = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "web_vitals",
              "metric": "LCP", "value": 1234.5, "rating": "good", "path": "/post/x" }
            """;
        var (ok, parsed, error) = Parse(valid);
        Assert.True(ok, error);
        Assert.Equal("LCP", parsed!.Properties["metric"]);
        Assert.Equal(1234.5, parsed.Properties["value"]);

        var missing = $$"""
            { "eventId": "{{Guid.NewGuid()}}", "eventType": "web_vitals", "metric": "LCP" }
            """;
        Assert.Equal("value_required", Parse(missing).Error);
    }

    [Fact]
    public void clientAt被规范化为UTC且非法时间被拒()
    {
        var okJson = PageView(",\"clientAt\":\"2026-12-27T15:40:00.000+08:00\"");
        var (ok, parsed, error) = Parse(okJson);
        Assert.True(ok, error);
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 7, 40, 0, TimeSpan.Zero), parsed!.ClientAt);

        var bad = PageView(",\"clientAt\":\"yesterday\"");
        Assert.Equal("clientAt_invalid", Parse(bad).Error);
    }

    [Fact]
    public void UTM顶层扁平写法也被接受且source_medium小写()
    {
        var json = PageView(",\"utmSource\":\"Newsletter\",\"utmMedium\":\"Email\",\"utmCampaign\":\"Spring\"");
        var (ok, parsed, error) = Parse(json);
        Assert.True(ok, error);
        Assert.Equal("newsletter", parsed!.Utm.Source);
        Assert.Equal("email", parsed.Utm.Medium);
        Assert.Equal("Spring", parsed.Utm.Campaign);
    }
}
