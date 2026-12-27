using Blog.Application.Services.Analytics;

namespace Blog.Tests.Unit;

public sealed class TrafficSourceClassifierTests
{
    private static readonly string[] SiteHosts = ["www.kkynet.site", "kkynet.site"];

    private static readonly AnalyticsUtmValues NoUtm = new(null, null, null, null, null);

    private static TrafficSourceResult Classify(string? referrer, AnalyticsUtmValues? utm = null,
        string? currentHost = "localhost") =>
        TrafficSourceClassifier.Classify(referrer, utm ?? NoUtm, SiteHosts, currentHost);

    [Fact]
    public void 无referrer无UTM为direct()
    {
        var result = Classify(null);
        Assert.Equal("direct", result.SourceType);
        Assert.Null(result.SourceDetail);
        Assert.Null(result.ReferrerHost);
        Assert.Null(result.ReferrerUrl);
    }

    [Fact]
    public void 站内相对路径归为internal()
    {
        var result = Classify("/post/abc?q=secret#frag");
        Assert.Equal("internal", result.SourceType);
        Assert.Null(result.ReferrerHost);
        Assert.Equal("/post/abc", result.ReferrerUrl);
    }

    [Fact]
    public void 站内绝对referrer归为internal且host规范化()
    {
        var result = Classify("https://www.kkynet.site/post/abc?q=1");
        Assert.Equal("internal", result.SourceType);
        Assert.Equal("kkynet.site", result.ReferrerHost);
        Assert.Equal("/post/abc", result.ReferrerUrl);
    }

    [Theory]
    [InlineData("https://www.google.com/search?q=any", "google")]
    [InlineData("https://www.google.co.jp/", "google")]
    [InlineData("https://www.bing.com/search?q=x", "bing")]
    [InlineData("https://www.baidu.com/s?wd=x", "baidu")]
    [InlineData("https://www.sogou.com/web?query=x", "sogou")]
    [InlineData("https://www.so.com/s?q=x", "so")]
    [InlineData("https://duckduckgo.com/", "duckduckgo")]
    [InlineData("https://yandex.ru/search/", "yandex")]
    public void 搜索引擎白名单(string referrer, string expectedDetail)
    {
        var result = Classify(referrer);
        Assert.Equal("search", result.SourceType);
        Assert.Equal(expectedDetail, result.SourceDetail);
    }

    [Theory]
    [InlineData("https://github.com/whyitsy", "github")]
    [InlineData("https://www.bilibili.com/video/BV1", "bilibili")]
    [InlineData("https://zhuanlan.zhihu.com/p/1", "zhihu")]
    [InlineData("https://weibo.com/1", "weibo")]
    public void 社交平台白名单(string referrer, string expectedDetail)
    {
        var result = Classify(referrer);
        Assert.Equal("social", result.SourceType);
        Assert.Equal(expectedDetail, result.SourceDetail);
    }

    [Fact]
    public void 其它外站归为referral并只保留host与path()
    {
        var result = Classify("https://user:pass@www.Example.org:8443/a/b?token=secret#frag");
        Assert.Equal("referral", result.SourceType);
        Assert.Equal("example.org", result.SourceDetail);
        Assert.Equal("example.org", result.ReferrerHost);
        Assert.Equal("/a/b", result.ReferrerUrl);
        Assert.DoesNotContain("secret", result.ReferrerUrl ?? string.Empty);
    }

    [Fact]
    public void 有UTM时优先归为campaign并取source为细分()
    {
        var utm = new AnalyticsUtmValues("newsletter", "email", "spring", "term", "content");
        var result = Classify("https://www.google.com/search?q=x", utm);
        Assert.Equal("campaign", result.SourceType);
        Assert.Equal("newsletter", result.SourceDetail);
    }

    [Fact]
    public void 只有utm_medium也归为campaign()
    {
        var utm = new AnalyticsUtmValues(null, "email", null, null, null);
        var result = Classify(null, utm);
        Assert.Equal("campaign", result.SourceType);
        Assert.Equal("email", result.SourceDetail);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,<script>")]
    [InlineData("not a url")]
    public void 非法referrer按无referrer处理(string referrer)
    {
        var result = Classify(referrer);
        Assert.Equal("direct", result.SourceType);
        Assert.Null(result.ReferrerHost);
        Assert.Null(result.ReferrerUrl);
    }

    [Fact]
    public void 私密路径referrer不落库()
    {
        var result = Classify("https://www.kkynet.site/admin/users?token=secret");
        Assert.Equal("internal", result.SourceType);
        Assert.Null(result.ReferrerUrl);
    }

    [Fact]
    public void 去掉用户信息与查询参数()
    {
        var result = TrafficSourceClassifier.SanitizeReferrer(
            "https://user:pass@example.com/path?x=1#frag");
        Assert.Equal(("example.com", "/path", false), result);
    }

    [Fact]
    public void 当前请求Host也视为站内()
    {
        var result = TrafficSourceClassifier.Classify(
            "http://localhost:8080/posts", NoUtm, SiteHosts, "localhost:8080");
        Assert.Equal("internal", result.SourceType);
        Assert.Equal("/posts", result.ReferrerUrl);
    }
}
