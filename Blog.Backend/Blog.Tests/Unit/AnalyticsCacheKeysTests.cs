using System.Text.RegularExpressions;
using Blog.Application.Interfaces;
using Blog.Application.Services.Post;

namespace Blog.Tests.Unit;

/// <summary>后台分析聚合缓存键：前缀隔离、含版本段、区间/时区分隔（避免不同查询互相串数据）</summary>
public sealed class AnalyticsCacheKeysTests
{
    private static readonly DateOnly From = new(2025, 6, 1);
    private static readonly DateOnly To = new(2025, 6, 30);

    [Fact]
    public void 所有聚合键都在analytics前缀下且带版本段()
    {
        var keys = new[]
        {
            CacheKeys.AnalyticsOverview(From, To, "Asia/Shanghai"),
            CacheKeys.AnalyticsTraffic(From, To, "Asia/Shanghai"),
            CacheKeys.AnalyticsAudience(From, To, "Asia/Shanghai"),
            CacheKeys.AnalyticsSearch(From, To, "Asia/Shanghai"),
            CacheKeys.AnalyticsContent(From, To, "Asia/Shanghai", 12),
            CacheKeys.AnalyticsSeo("https://www.example.com"),
            CacheKeys.AnalyticsOps(From, To, "Asia/Shanghai"),
        };

        // 版本段必须与其它缓存键同源（避免提升 Version 时 analytics 缓存静默不失效）
        var versionMatch = Regex.Match(CacheKeys.PostList(new PostQueryRequest()), ":v(\\d+):");
        Assert.True(versionMatch.Success);
        var version = versionMatch.Groups[1].Value;

        foreach (var key in keys)
        {
            Assert.StartsWith("blog:analytics:", key);
            var match = Regex.Match(key, ":v(\\d+):");
            Assert.True(match.Success, $"缓存键缺少版本段：{key}");
            Assert.Equal(version, match.Groups[1].Value);
        }
    }

    [Fact]
    public void 不同端点_区间_时区的键互不相同()
    {
        var overview = CacheKeys.AnalyticsOverview(From, To, "Asia/Shanghai");
        Assert.NotEqual(overview, CacheKeys.AnalyticsTraffic(From, To, "Asia/Shanghai"));
        Assert.NotEqual(overview, CacheKeys.AnalyticsAudience(From, To, "Asia/Shanghai"));
        Assert.NotEqual(overview, CacheKeys.AnalyticsSearch(From, To, "Asia/Shanghai"));
        Assert.NotEqual(overview, CacheKeys.AnalyticsContent(From, To, "Asia/Shanghai", 12));
        Assert.NotEqual(overview, CacheKeys.AnalyticsOps(From, To, "Asia/Shanghai"));

        Assert.NotEqual(overview, CacheKeys.AnalyticsOverview(From, To.AddDays(1), "Asia/Shanghai"));
        Assert.NotEqual(overview, CacheKeys.AnalyticsOverview(From.AddDays(1), To, "Asia/Shanghai"));
        Assert.NotEqual(overview, CacheKeys.AnalyticsOverview(From, To, "UTC"));
        Assert.NotEqual(overview, CacheKeys.AnalyticsSearch(From, To, "UTC"));
    }

    [Fact]
    public void 内容键区分陈旧阈值_Seo键区分规范域名()
    {
        var content12 = CacheKeys.AnalyticsContent(From, To, "Asia/Shanghai", 12);
        var content24 = CacheKeys.AnalyticsContent(From, To, "Asia/Shanghai", 24);
        Assert.NotEqual(content12, content24);
        Assert.EndsWith(":s12", content12);
        Assert.EndsWith(":s24", content24);

        Assert.NotEqual(
            CacheKeys.AnalyticsSeo("https://a.example"),
            CacheKeys.AnalyticsSeo("https://b.example"));
        Assert.StartsWith(CacheKeys.AnalyticsPrefix, CacheKeys.AnalyticsSeo("https://a.example"));
    }

    [Fact]
    public void 日期格式固定为yyyy_MM_dd()
    {
        var key = CacheKeys.AnalyticsOverview(From, To, "Asia/Shanghai");
        Assert.Contains(":2025-06-01:2025-06-30:", key);
    }

    [Fact]
    public void 访问明细不提供缓存键()
    {
        // 访问明细包含原始 IP（AdminOnly），按设计不进入缓存；CacheKeys 不应有对应方法
        var methods = typeof(CacheKeys).GetMethods().Select(m => m.Name).ToArray();
        Assert.DoesNotContain("AnalyticsVisits", methods);
    }
}
