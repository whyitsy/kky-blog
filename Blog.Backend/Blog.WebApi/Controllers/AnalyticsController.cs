using System.Text.Json;
using Blog.Application.Common;
using Blog.Application.Common.Exceptions;
using Blog.Application.Interfaces;
using Blog.Application.Services.Analytics;
using Blog.WebApi.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Blog.WebApi.Controllers
{
    /// <summary>
    /// 第一方匿名分析采集与退出/恢复（匿名同源，不开放 CORS）。
    ///
    /// <para><b>隐私边界</b>：不写 UserId/SessionId/长期 IP 哈希；采集请求体与原始 IP 不写应用日志；
    /// 带 <c>blog_optout</c> Cookie 的采集请求直接按空结果接受、不落库。</para>
    /// </summary>
    [ApiController]
    [Route("api/analytics")]
    public class AnalyticsController : ControllerBase
    {
        private const string JsonContentType = "application/json";

        private readonly IAnalyticsCollectService _collect;
        private readonly IClientInfo _clientInfo;
        private readonly VisitorIdGenerator _visitorIds;
        private readonly AnalyticsOptions _options;
        private readonly TimeProvider _timeProvider;
        private readonly IHostEnvironment _environment;

        public AnalyticsController(
            IAnalyticsCollectService collect,
            IClientInfo clientInfo,
            VisitorIdGenerator visitorIds,
            AnalyticsOptions options,
            TimeProvider timeProvider,
            IHostEnvironment environment)
        {
            _collect = collect;
            _clientInfo = clientInfo;
            _visitorIds = visitorIds;
            _options = options;
            _timeProvider = timeProvider;
            _environment = environment;
        }

        /// <summary>
        /// 批量采集事件。请求体 <c>{ "events": [...] }</c>，最多 20 条、32 KB。
        /// 响应 <c>{ accepted, rejected }</c>；重复 eventId 按幂等成功计入 accepted。
        /// </summary>
        [HttpPost("collect")]
        [AllowAnonymous]
        public async Task<ApiResponse<AnalyticsCollectResultDto>> Collect(CancellationToken cancellationToken)
        {
            Response.Headers.CacheControl = "no-store";

            // 用户已退出：服务端兜底拒收（前端同时会停止发送），不签发/不刷新 blog_vid
            if (Request.Cookies.ContainsKey(AnalyticsCookiePolicy.OptOutCookieName))
                return ApiResponse<AnalyticsCollectResultDto>.Ok(new AnalyticsCollectResultDto(0, 0));

            if (!IsJsonContentType(Request.ContentType))
                throw new BusinessException("请求体必须为 application/json", ErrorCodes.InvalidArgument);

            var body = await ReadBodyAsync(_options.MaxRequestBodyBytes, cancellationToken);

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(body);
            }
            catch (JsonException)
            {
                throw new BusinessException("请求体格式不正确", ErrorCodes.InvalidArgument);
            }

            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("events", out var eventsElement) ||
                    eventsElement.ValueKind != JsonValueKind.Array)
                {
                    throw new BusinessException("请求体必须包含 events 数组", ErrorCodes.InvalidArgument);
                }

                var events = eventsElement.EnumerateArray().ToList();
                if (events.Count == 0)
                    throw new BusinessException("events 不能为空", ErrorCodes.InvalidArgument);
                if (events.Count > _options.MaxEventsPerRequest)
                    throw new BusinessException(
                        $"单次最多上报 {_options.MaxEventsPerRequest} 条事件", ErrorCodes.InvalidArgument);

                var now = _timeProvider.GetUtcNow();
                var visitorId = Guid.Empty;
                var hasVisitorCookie = Request.Cookies.TryGetValue(
                    AnalyticsCookiePolicy.VisitorCookieName, out var rawVisitorId) &&
                    VisitorIdGenerator.TryReadCookie(rawVisitorId, out visitorId);
                if (!hasVisitorCookie)
                    visitorId = _visitorIds.CreateFallback(_clientInfo.IpAddress, _clientInfo.UserAgent, now);

                var result = await _collect.CollectAsync(events, visitorId, cancellationToken);

                if (!hasVisitorCookie)
                    SetVisitorCookie(visitorId, now);

                return ApiResponse<AnalyticsCollectResultDto>.Ok(result);
            }
        }

        /// <summary>退出统计：设置 HttpOnly 的 <c>blog_optout</c>（1 年）并清除 <c>blog_vid</c>。</summary>
        [HttpPost("optout")]
        [AllowAnonymous]
        public ApiResponse<object?> OptOut()
        {
            Response.Headers.CacheControl = "no-store";
            var secure = IsSecureCookieRequired();
            var now = _timeProvider.GetUtcNow();

            Response.Cookies.Append(
                AnalyticsCookiePolicy.OptOutCookieName,
                "1",
                AnalyticsCookiePolicy.OptOutCookieOptions(secure, now, _options.OptOutCookieDays));
            Response.Cookies.Delete(
                AnalyticsCookiePolicy.VisitorCookieName,
                AnalyticsCookiePolicy.DeletedCookieOptions(secure));

            return ApiResponse.Ok();
        }

        /// <summary>恢复统计：清除 <c>blog_optout</c>；下一次采集会重新签发 <c>blog_vid</c>。</summary>
        [HttpPost("optin")]
        [AllowAnonymous]
        public ApiResponse<object?> OptIn()
        {
            Response.Headers.CacheControl = "no-store";
            var secure = IsSecureCookieRequired();

            Response.Cookies.Delete(
                AnalyticsCookiePolicy.OptOutCookieName,
                AnalyticsCookiePolicy.DeletedCookieOptions(secure));

            return ApiResponse.Ok();
        }

        private bool IsSecureCookieRequired() => Request.IsHttps || _environment.IsProduction();

        private void SetVisitorCookie(Guid visitorId, DateTimeOffset now)
        {
            Response.Cookies.Append(
                AnalyticsCookiePolicy.VisitorCookieName,
                visitorId.ToString("D"),
                AnalyticsCookiePolicy.VisitorCookieOptions(
                    IsSecureCookieRequired(), now, _options.VisitorCookieDays));
        }

        private static bool IsJsonContentType(string? contentType) =>
            !string.IsNullOrWhiteSpace(contentType) &&
            contentType.StartsWith(JsonContentType, StringComparison.OrdinalIgnoreCase);

        /// <summary>读取请求体并强制上限：超限（含 chunked 无 Content-Length）返回 413 / 4130。</summary>
        private async Task<byte[]> ReadBodyAsync(int maxBytes, CancellationToken cancellationToken)
        {
            if (Request.ContentLength is long contentLength && contentLength > maxBytes)
                throw new BusinessException("请求体过大", ErrorCodes.PayloadTooLarge);

            if (Request.ContentLength == 0)
                return [];

            using var memory = new MemoryStream();
            var buffer = new byte[8192];
            var total = 0;
            while (true)
            {
                var read = await Request.Body.ReadAsync(buffer, cancellationToken);
                if (read == 0) break;
                total += read;
                if (total > maxBytes)
                    throw new BusinessException("请求体过大", ErrorCodes.PayloadTooLarge);
                memory.Write(buffer, 0, read);
            }
            return memory.ToArray();
        }
    }
}
