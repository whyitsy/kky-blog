using System.Diagnostics;
using System.Text.RegularExpressions;
using Blog.Application.Interfaces;
using Microsoft.AspNetCore.Routing;

namespace Blog.WebApi.Middleware
{
    /// <summary>
    /// 请求指标采集：按小时桶 + 规范化路由模板 + 方法和状态码聚合；不记录 query/IP/UA。
    /// 放在 ExceptionHandlingMiddleware 内层、枚举处理外层，确保异常请求也按最终状态记一次；
    /// 内部上报路径 /api/internal 自身不记入指标。
    /// </summary>
    public sealed class RequestMetricsMiddleware
    {
        private static readonly Regex RouteParamRegex = new(@"\{[^}]+\}", RegexOptions.Compiled);
        private readonly RequestDelegate _next;
        private readonly ILogger<RequestMetricsMiddleware> _logger;

        public RequestMetricsMiddleware(RequestDelegate next, ILogger<RequestMetricsMiddleware> logger)
        {
            _next = next;
            _logger = logger;
        }

        public async Task InvokeAsync(HttpContext context, IRequestMetricsRecorder recorder)
        {
            if (context.Request.Path.StartsWithSegments("/api/internal", StringComparison.OrdinalIgnoreCase))
            {
                await _next(context);
                return;
            }

            var startedAt = DateTimeOffset.UtcNow;
            var started = Stopwatch.GetTimestamp();
            var failed = false;
            try
            {
                await _next(context);
            }
            catch
            {
                failed = true;
                throw;
            }
            finally
            {
                var elapsedMs = (int)Math.Min(int.MaxValue, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                var status = failed ? 500 : context.Response.StatusCode;
                var bucket = new DateTimeOffset(startedAt.Year, startedAt.Month, startedAt.Day, startedAt.Hour, 0, 0, TimeSpan.Zero);
                var sample = new RequestMetricSample(
                    bucket,
                    "webapi",
                    NormalizeRoute(context),
                    context.Request.Method.ToUpperInvariant(),
                    status,
                    1,
                    elapsedMs,
                    elapsedMs);
                try
                {
                    await recorder.RecordAsync(sample, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "RequestMetrics 记录失败，已忽略");
                }
            }
        }

        /// <summary>规范化路由模板：去掉参数名/约束统一为 {id}；未匹配路径统一归为 unmatched，避免高基数。</summary>
        internal static string NormalizeRoute(HttpContext context)
        {
            var endpoint = context.GetEndpoint();
            if (endpoint is RouteEndpoint routeEndpoint && !string.IsNullOrWhiteSpace(routeEndpoint.RoutePattern.RawText))
            {
                var raw = "/" + routeEndpoint.RoutePattern.RawText.Trim().Trim('/');
                raw = RouteParamRegex.Replace(raw, "{id}").ToLowerInvariant();
                return raw.Length <= 200 ? raw : raw[..200];
            }
            return "unmatched";
        }
    }
}
