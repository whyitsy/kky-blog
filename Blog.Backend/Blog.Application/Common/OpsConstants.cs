namespace Blog.Application.Common
{
    /// <summary>安全事件类型（与后台展示/查询口径一致）</summary>
    public static class SecurityEventTypes
    {
        public const string LoginFailed = "login_failed";
        public const string RateLimited = "rate_limited";
    }
}
