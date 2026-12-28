using Blog.Application.Interfaces;
using Blog.WebApi.Middleware;
using Microsoft.AspNetCore.Http;

namespace Blog.Tests.Unit;

/// <summary>
/// B11：SSR 内部只读令牌判定。只有 GET/HEAD + 单一正确令牌 + 非后台/认证路径才豁免限流；
/// 未配置令牌或任何其它情况一律不豁免（限流行为与原来一致）。
/// </summary>
public sealed class SsrInternalTokenTests
{
    private const string Token = "ssr-internal-test-token-0123456789abcdef";

    private static HttpRequest Request(string method, string path, params string[] tokenValues)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        if (tokenValues.Length > 0)
            context.Request.Headers[SsrOptions.InternalTokenHeaderName] = tokenValues;
        return context.Request;
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public void 公开只读请求_令牌正确_豁免限流(string method)
    {
        var request = Request(method, "/api/posts/by-slug/test", Token);
        Assert.True(RateLimitingMiddleware.IsTrustedSsrReadRequest(request, Token));
    }

    [Fact]
    public void 令牌前后空白被忽略()
    {
        var request = Request("GET", "/api/site/config", $"  {Token}  ");
        Assert.True(RateLimitingMiddleware.IsTrustedSsrReadRequest(request, $" {Token}\n"));
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("PATCH")]
    public void 非只读方法_即使令牌正确也不豁免(string method)
    {
        var request = Request(method, "/api/posts", Token);
        Assert.False(RateLimitingMiddleware.IsTrustedSsrReadRequest(request, Token));
    }

    [Theory]
    [InlineData("/api/admin/analytics/overview")]
    [InlineData("/api/admin/posts")]
    [InlineData("/api/auth/me")]
    [InlineData("/api/auth/login")]
    public void 后台与认证路径_即使令牌正确也不豁免(string path)
    {
        var request = Request("GET", path, Token);
        Assert.False(RateLimitingMiddleware.IsTrustedSsrReadRequest(request, Token));
    }

    [Fact]
    public void 未配置令牌_即使请求带头也不豁免()
    {
        var request = Request("GET", "/api/posts", Token);
        Assert.False(RateLimitingMiddleware.IsTrustedSsrReadRequest(request, null));
        Assert.False(RateLimitingMiddleware.IsTrustedSsrReadRequest(request, ""));
        Assert.False(RateLimitingMiddleware.IsTrustedSsrReadRequest(request, "   "));
    }

    [Fact]
    public void 缺少令牌或令牌错误_不豁免()
    {
        var missing = Request("GET", "/api/posts");
        Assert.False(RateLimitingMiddleware.IsTrustedSsrReadRequest(missing, Token));

        var wrong = Request("GET", "/api/posts", "wrong-token");
        Assert.False(RateLimitingMiddleware.IsTrustedSsrReadRequest(wrong, Token));
    }

    [Fact]
    public void 多个同名请求头_不豁免()
    {
        var request = Request("GET", "/api/posts", Token, Token);
        Assert.False(RateLimitingMiddleware.IsTrustedSsrReadRequest(request, Token));
    }
}
