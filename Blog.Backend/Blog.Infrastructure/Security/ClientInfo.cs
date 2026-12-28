using Blog.Application.Interfaces;
using Blog.Application.Services.Analytics;
using Microsoft.AspNetCore.Http;

namespace Blog.Infrastructure.Security
{
    /// <summary>
    /// 当前请求的客户端信息。IP 通过 <see cref="ClientIpResolver"/> 按可信代理边界解析：
    /// 只有来自可信代理（默认回环/私网）的请求才采信 <c>X-Forwarded-For</c>，
    /// 公网直连客户端自带的 XFF 一律忽略。限流中间件与匿名采集共用这一实现。
    /// </summary>
    public sealed class ClientInfo : IClientInfo
    {
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly AnalyticsOptions _options;

        public ClientInfo(IHttpContextAccessor httpContextAccessor, AnalyticsOptions options)
        {
            _httpContextAccessor = httpContextAccessor;
            _options = options;
        }

        private HttpContext? Context => _httpContextAccessor.HttpContext;

        public string? IpAddress
        {
            get
            {
                var context = Context;
                if (context is null) return null;
                var forwarded = context.Request.Headers["X-Forwarded-For"].ToString();
                return ClientIpResolver.Resolve(
                    context.Connection.RemoteIpAddress, forwarded, _options.TrustedProxyCidrs);
            }
        }

        public string UserAgent => Context?.Request.Headers.UserAgent.ToString() ?? string.Empty;

        public string Host =>
            TrafficSourceClassifier.NormalizeHost(Context?.Request.Host.Host) ?? string.Empty;

        public bool IsHttps => Context?.Request.IsHttps ?? false;
    }
}
