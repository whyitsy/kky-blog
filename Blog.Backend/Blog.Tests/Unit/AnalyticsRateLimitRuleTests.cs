using System.Text.Json;
using Blog.Application.Interfaces;
using Blog.WebApi.Middleware;
using Microsoft.AspNetCore.Http;

namespace Blog.Tests.Unit;

/// <summary>
/// 限流规则顺序测试：采集专用规则必须排在通用 write 规则之前（中间件命中第一条即停），
/// 并且开发/生产配置都要有——历史上生产曾漏配整节规则导致限流静默失效。
/// </summary>
public sealed class AnalyticsRateLimitRuleTests
{
    public static TheoryData<string> ConfigFiles() => new()
    {
        "appsettings.Development.json",
        "appsettings.Production.json",
    };

    private static string WebApiDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Blog.Backend.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "Blog.WebApi");
    }

    private static List<RateLimitRule> ReadRules(string fileName)
    {
        var path = Path.Combine(WebApiDirectory(), fileName);
        Assert.True(File.Exists(path), $"找不到配置文件：{path}");
        var json = File.ReadAllText(path);
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });

        var rules = document.RootElement.GetProperty("RateLimit").GetProperty("Rules");
        var result = new List<RateLimitRule>();
        foreach (var rule in rules.EnumerateArray())
        {
            result.Add(new RateLimitRule
            {
                Name = rule.GetProperty("Name").GetString()!,
                PathPrefix = rule.GetProperty("PathPrefix").GetString()!,
                Method = rule.GetProperty("Method").GetString()!,
                Granularity = rule.GetProperty("Granularity").GetString()!,
                Capacity = rule.GetProperty("Capacity").GetInt32(),
                TokensPerSecond = rule.GetProperty("TokensPerSecond").GetInt32(),
            });
        }
        return result;
    }

    [Theory]
    [MemberData(nameof(ConfigFiles))]
    public void 采集专用规则存在且排在通用write规则之前(string fileName)
    {
        var rules = ReadRules(fileName);

        var analyticsIndex = rules.FindIndex(r => r.Name == "analytics");
        var writeIndex = rules.FindIndex(r => r.Name == "write");

        Assert.True(analyticsIndex >= 0, $"{fileName} 缺少 analytics 限流规则");
        Assert.True(writeIndex >= 0, $"{fileName} 缺少 write 限流规则");
        Assert.True(analyticsIndex < writeIndex,
            $"{fileName} 中 analytics 规则（#{analyticsIndex}）必须排在 write 规则（#{writeIndex}）之前");

        var analytics = rules[analyticsIndex];
        Assert.Equal("/api/analytics", analytics.PathPrefix);
        Assert.Equal("POST", analytics.Method);
        Assert.True(analytics.Capacity > 0);
        Assert.True(analytics.TokensPerSecond > 0);
    }

    [Theory]
    [MemberData(nameof(ConfigFiles))]
    public void 采集与退出端点命中analytics规则_其它路径按原规则(string fileName)
    {
        var rules = ReadRules(fileName);

        Assert.Equal("analytics", RateLimitingMiddleware.MatchRule(
            new PathString("/api/analytics/collect"), "POST", rules)!.Name);
        Assert.Equal("analytics", RateLimitingMiddleware.MatchRule(
            new PathString("/api/analytics/optout"), "POST", rules)!.Name);
        Assert.Equal("analytics", RateLimitingMiddleware.MatchRule(
            new PathString("/api/analytics/optin"), "POST", rules)!.Name);

        Assert.Equal("write", RateLimitingMiddleware.MatchRule(
            new PathString("/api/posts"), "POST", rules)!.Name);
        Assert.Equal("write", RateLimitingMiddleware.MatchRule(
            new PathString("/api/auth/login"), "POST", rules)!.Name);
        Assert.Equal("search", RateLimitingMiddleware.MatchRule(
            new PathString("/api/posts/search"), "GET", rules)!.Name);
        Assert.Equal("default", RateLimitingMiddleware.MatchRule(
            new PathString("/api/admin/analytics/overview"), "GET", rules)!.Name);
        Assert.Equal("default", RateLimitingMiddleware.MatchRule(
            new PathString("/api/analytics/collect"), "GET", rules)!.Name);
        Assert.Null(RateLimitingMiddleware.MatchRule(
            new PathString("/health"), "GET", rules));
    }
}
