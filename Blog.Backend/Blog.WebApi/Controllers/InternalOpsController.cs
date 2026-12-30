using Blog.Application.Common;
using Blog.Application.Common.Exceptions;
using Blog.Application.Interfaces;
using Blog.WebApi.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Blog.WebApi.Controllers
{
    /// <summary>
    /// SSR → WebApi 内部上报（容器网络可达，Nginx 对 /api/internal 返回 404）：
    /// 请求指标与 SEO 路由事件（301/404/410）。仅接受与 SSR 共享的内部令牌；
    /// 不保存 IP/UA/query，不记录凭据。
    /// </summary>
    [ApiController]
    [Route("api/internal")]
    [AllowAnonymous]
    public class InternalOpsController : ControllerBase
    {
        private const int MaxBatchItems = 200;
        private readonly IRequestMetricsRecorder _requestMetrics;
        private readonly ISeoRouteEventRecorder _seoRouteEvents;
        private readonly SsrOptions _ssr;

        public InternalOpsController(
            IRequestMetricsRecorder requestMetrics,
            ISeoRouteEventRecorder seoRouteEvents,
            IOptions<SsrOptions> ssrOptions)
        {
            _requestMetrics = requestMetrics;
            _seoRouteEvents = seoRouteEvents;
            _ssr = ssrOptions.Value;
        }

        [HttpPost("request-metrics")]
        [RequestSizeLimit(128 * 1024)]
        public async Task<ApiResponse<bool>> ReportRequestMetrics(
            [FromBody] RequestMetricsReportRequest? request, CancellationToken cancellationToken)
        {
            EnsureInternalToken();
            Response.Headers.CacheControl = "no-store";
            var items = request?.Items ?? [];
            if (items.Count == 0) return ApiResponse<bool>.Ok(true);
            if (items.Count > MaxBatchItems)
                throw new BusinessException($"单次上报最多 {MaxBatchItems} 条", ErrorCodes.InvalidArgument);

            var samples = new List<RequestMetricSample>(items.Count);
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item.Route)) continue;
                var route = item.Route.Trim();
                var cut = route.IndexOfAny(['?', '#']);
                if (cut >= 0) route = route[..cut];
                if (!route.StartsWith('/')) route = "/" + route;
                if (route.Length > 200) route = route[..200];
                var method = string.IsNullOrWhiteSpace(item.Method) ? "GET" : item.Method.Trim().ToUpperInvariant();
                if (method.Length > 10) method = method[..10];
                var status = item.Status is >= 100 and <= 599 ? item.Status : 500;
                var count = item.Count > 0 ? item.Count : 1;
                samples.Add(new RequestMetricSample(
                    item.BucketStart.ToUniversalTime(),
                    "ssr",
                    route,
                    method,
                    status,
                    count,
                    Math.Max(0L, item.TotalDurationMs),
                    Math.Max(0, item.MaxDurationMs)));
            }

            await _requestMetrics.RecordBatchAsync(samples, cancellationToken);
            return ApiResponse<bool>.Ok(true);
        }

        [HttpPost("seo-route-events")]
        [RequestSizeLimit(128 * 1024)]
        public async Task<ApiResponse<bool>> ReportSeoRouteEvents(
            [FromBody] SeoRouteEventsReportRequest? request, CancellationToken cancellationToken)
        {
            EnsureInternalToken();
            Response.Headers.CacheControl = "no-store";
            var items = request?.Items ?? [];
            if (items.Count == 0) return ApiResponse<bool>.Ok(true);
            if (items.Count > MaxBatchItems)
                throw new BusinessException($"单次上报最多 {MaxBatchItems} 条", ErrorCodes.InvalidArgument);

            var samples = new List<SeoRouteEventSample>(items.Count);
            foreach (var item in items)
            {
                if (item.Status is not (301 or 404 or 410)) continue;
                if (string.IsNullOrWhiteSpace(item.Path)) continue;
                var path = item.Path.Trim();
                var cut = path.IndexOfAny(['?', '#']);
                if (cut >= 0) path = path[..cut];
                if (!path.StartsWith('/')) path = "/" + path;
                if (path.Length > 500) path = path[..500];
                samples.Add(new SeoRouteEventSample(
                    item.OccurredAt == default ? DateTimeOffset.UtcNow : item.OccurredAt.ToUniversalTime(),
                    path,
                    item.Status,
                    string.IsNullOrWhiteSpace(item.RedirectTo) ? null : item.RedirectTo.Trim(),
                    "ssr",
                    item.IsBot));
            }

            await _seoRouteEvents.RecordBatchAsync(samples, cancellationToken);
            return ApiResponse<bool>.Ok(true);
        }

        private void EnsureInternalToken()
        {
            if (!SsrTokenValidator.IsValid(Request, _ssr.InternalToken))
                throw new BusinessException("内部接口令牌无效", ErrorCodes.Unauthorized);
        }
    }

    public sealed record RequestMetricsReportRequest(IReadOnlyList<RequestMetricReportItem>? Items);

    public sealed record RequestMetricReportItem(
        DateTimeOffset BucketStart,
        string? Route,
        string? Method,
        int Status,
        int Count,
        long TotalDurationMs,
        int MaxDurationMs);

    public sealed record SeoRouteEventsReportRequest(IReadOnlyList<SeoRouteEventReportItem>? Items);

    public sealed record SeoRouteEventReportItem(
        DateTimeOffset OccurredAt,
        string? Path,
        int Status,
        string? RedirectTo,
        bool? IsBot);
}
