using Microsoft.AspNetCore.Http;

namespace Blog.WebApi.Security
{
    /// <summary>
    /// 匿名分析 Cookie 策略（集中一处，便于测试属性）：
    /// <list type="bullet">
    ///   <item><c>blog_vid</c>：HttpOnly、SameSite=Lax、Path=/、默认 180 天；Secure 在生产或 HTTPS 请求下开启；</item>
    ///   <item><c>blog_optout</c>：同上属性，默认 1 年；</item>
    ///   <item>不设任何会话 Cookie（会话由查询时按事件间隔计算）。</item>
    /// </list>
    /// </summary>
    public static class AnalyticsCookiePolicy
    {
        public const string VisitorCookieName = "blog_vid";
        public const string OptOutCookieName = "blog_optout";

        public static CookieOptions VisitorCookieOptions(bool secure, DateTimeOffset now, int days) => new()
        {
            HttpOnly = true,
            Secure = secure,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            MaxAge = TimeSpan.FromDays(days),
            Expires = now.AddDays(days),
            IsEssential = false,
        };

        public static CookieOptions OptOutCookieOptions(bool secure, DateTimeOffset now, int days) => new()
        {
            HttpOnly = true,
            Secure = secure,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            MaxAge = TimeSpan.FromDays(days),
            Expires = now.AddDays(days),
            IsEssential = true,
        };

        /// <summary>清除 Cookie 用的选项（Expires 设为过去 / MaxAge=0）</summary>
        public static CookieOptions DeletedCookieOptions(bool secure) => new()
        {
            HttpOnly = true,
            Secure = secure,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            MaxAge = TimeSpan.Zero,
            Expires = DateTimeOffset.UnixEpoch,
        };
    }
}
