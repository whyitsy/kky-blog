using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Blog.Application.Interfaces;

namespace Blog.Application.Services.Analytics
{
    /// <summary>
    /// 访客 ID 生成：
    /// <list type="bullet">
    ///   <item>有合法 <c>blog_vid</c> Cookie 时直接用 Cookie 值（180 天，服务端签发）；</item>
    ///   <item>无 Cookie 时用当日 <c>HMAC(secret, 规范化 IP + UA + 本地日期)</c> 派生 UUID，
    ///         并把同一值写入 <c>blog_vid</c> Cookie。这样：
    ///         接受 Cookie 的浏览器当天不会因为「先用派生 ID 再发新 Cookie」被拆成两个访客；
    ///         Cookie 被拒绝时同一 IP+UA 在自然日内仍得到稳定 ID（按日轮换、不跨日关联）。</item>
    /// </list>
    /// 不设会话 Cookie、不存 SessionId、不存长期 IP 哈希。
    /// </summary>
    public sealed class VisitorIdGenerator
    {
        private readonly byte[] _secret;
        private readonly TimeZoneInfo _timeZone;

        public VisitorIdGenerator(AnalyticsOptions options)
        {
            _secret = Encoding.UTF8.GetBytes(options.VisitorHashSecret ?? string.Empty);
            _timeZone = TimeZoneInfo.FindSystemTimeZoneById(options.Timezone);
        }

        /// <summary>无 Cookie 回退：按站点时区的自然日派生 UUID（同一日同 IP+UA 幂等）</summary>
        public Guid CreateFallback(string? ipAddress, string? userAgent, DateTimeOffset nowUtc)
        {
            var localDate = DateOnly
                .FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, _timeZone).DateTime)
                .ToString(AnalyticsDateRange.DateFormat, CultureInfo.InvariantCulture);
            var normalizedIp = string.IsNullOrWhiteSpace(ipAddress) ? "unknown" : ipAddress.Trim();
            var normalizedUa = userAgent?.Trim() ?? string.Empty;

            var payload = $"{normalizedIp}\n{normalizedUa}\n{localDate}";
            var hash = HMACSHA256.HashData(_secret, Encoding.UTF8.GetBytes(payload));
            return new Guid(hash.AsSpan(0, 16));
        }

        /// <summary>Cookie 值是合法且非空的 UUID 时视为已有访客 ID</summary>
        public static bool TryReadCookie(string? cookieValue, out Guid visitorId) =>
            Guid.TryParse(cookieValue, out visitorId) && visitorId != Guid.Empty;
    }
}
