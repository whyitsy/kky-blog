using Blog.WebApi.Security;
using Microsoft.AspNetCore.Http;

namespace Blog.Tests.Unit;

public sealed class AnalyticsCookiePolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void 访客Cookie属性_HttpOnly_SameSiteLax_Path_180天()
    {
        var options = AnalyticsCookiePolicy.VisitorCookieOptions(secure: true, Now, 180);

        Assert.True(options.HttpOnly);
        Assert.True(options.Secure);
        Assert.Equal(SameSiteMode.Lax, options.SameSite);
        Assert.Equal("/", options.Path);
        Assert.Equal(TimeSpan.FromDays(180), options.MaxAge);
        Assert.Equal(Now.AddDays(180), options.Expires);
    }

    [Fact]
    public void 非HTTPS开发环境不强制Secure()
    {
        var options = AnalyticsCookiePolicy.VisitorCookieOptions(secure: false, Now, 180);
        Assert.False(options.Secure);
        Assert.True(options.HttpOnly);
        Assert.Equal(SameSiteMode.Lax, options.SameSite);
    }

    [Fact]
    public void 退出Cookie属性_1年()
    {
        var options = AnalyticsCookiePolicy.OptOutCookieOptions(secure: true, Now, 365);

        Assert.True(options.HttpOnly);
        Assert.True(options.Secure);
        Assert.Equal(SameSiteMode.Lax, options.SameSite);
        Assert.Equal("/", options.Path);
        Assert.Equal(TimeSpan.FromDays(365), options.MaxAge);
        Assert.Equal(Now.AddDays(365), options.Expires);
    }

    [Fact]
    public void 清除Cookie使用过去过期时间与MaxAge0()
    {
        var options = AnalyticsCookiePolicy.DeletedCookieOptions(secure: true);

        Assert.Equal(TimeSpan.Zero, options.MaxAge);
        Assert.Equal(DateTimeOffset.UnixEpoch, options.Expires);
        Assert.Equal("/", options.Path);
        Assert.True(options.HttpOnly);
        Assert.Equal(SameSiteMode.Lax, options.SameSite);
    }

    [Fact]
    public void Cookie名固定为blog_vid与blog_optout()
    {
        Assert.Equal("blog_vid", AnalyticsCookiePolicy.VisitorCookieName);
        Assert.Equal("blog_optout", AnalyticsCookiePolicy.OptOutCookieName);
    }
}
