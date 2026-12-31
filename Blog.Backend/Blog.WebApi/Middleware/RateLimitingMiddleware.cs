using Blog.Application.Common;
using Blog.Application.Interfaces;
using Blog.Infrastructure.RateLimiting;
using Blog.WebApi.Security;
using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Blog.WebApi.Middleware
{
    /// <summary>
    /// 令牌桶限流中间件。规则来自配置文件（路径前缀 + 方法 + 粒度 + 容量/速率），
    /// 优先 Redis 分布式桶，Redis 故障时按配置降级为内存桶或放行。
    /// 触发限流返回 429 + ApiResponse(code=4091) + Retry-After 头。
    /// </summary>
    public class RateLimitingMiddleware
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
        private static readonly ConcurrentDictionary<string, DateTimeOffset> LastRateLimitRecorded = new();
        private static readonly TimeSpan RateLimitRecordWindow = TimeSpan.FromSeconds(60);

        private readonly RequestDelegate _next;
        private readonly ILogger<RateLimitingMiddleware> _logger;

        public RateLimitingMiddleware(RequestDelegate next, ILogger<RateLimitingMiddleware> logger)
        {
            _next = next;
            _logger = logger;
        }

        public async Task InvokeAsync(
            HttpContext context,
            IOptions<RateLimitOptions> options,
            IOptions<SsrOptions> ssrOptions,
            RedisTokenBucketLimiter redisLimiter,
            InMemoryTokenBucketLimiter memoryLimiter,
            IClientInfo clientInfo,
            ISecurityEventRecorder securityEvents)
        {
            var config = options.Value;
            if (!config.Enabled || !context.Request.Path.StartsWithSegments("/api"))
            {
                await _next(context);
                return;
            }

            // SSR 内部只读调用：与读者共用按 IP 桶会被误伤（SSR 预取 → 429 → 整站 5xx）。
            // 只有公开 GET/HEAD + 令牌匹配才豁免；POST/后台/认证接口仍正常限流。
            if (IsTrustedSsrReadRequest(context.Request, ssrOptions.Value.InternalToken))
            {
                await _next(context);
                return;
            }

            var rule = MatchRule(context.Request.Path, context.Request.Method, config.Rules);
            if (rule is null)
            {
                await _next(context);
                return;
            }

            // 与匿名采集共用同一份可信 IP 解析（只采信可信代理转发的 X-Forwarded-For）
            var bucketKey = BuildBucketKey(context.Request, rule, clientInfo.IpAddress);

            RateLimitResult result;
            try
            {
                result = await redisLimiter.AcquireAsync(bucketKey, rule.Capacity, rule.TokensPerSecond, context.RequestAborted);
            }
            catch (Exception ex) when (ex is RedisConnectionException or RedisTimeoutException or InvalidOperationException)
            {
                if (!config.FallbackToMemory)
                {
                    _logger.LogWarning(ex, "Redis 限流不可用，按配置放行 {Path}", context.Request.Path);
                    await _next(context);
                    return;
                }

                _logger.LogWarning(ex, "Redis 限流不可用，降级内存限流 {Path}", context.Request.Path);
                result = await memoryLimiter.AcquireAsync(bucketKey, rule.Capacity, rule.TokensPerSecond, context.RequestAborted);
            }

            if (!result.Allowed)
            {
                // 不在日志里输出 bucketKey（其中含客户端 IP）；只留规则名与路径
                _logger.LogWarning("限流触发 规则={Rule} Path={Path}", rule.Name, context.Request.Path);

                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(result.RetryAfterSeconds)).ToString();
                context.Response.ContentType = "application/json; charset=utf-8";
                await context.Response.WriteAsync(JsonSerializer.Serialize(
                    ApiResponse.Fail(ErrorCodes.RateLimited, "请求过于频繁，请稍后再试"), JsonOptions));
                // 同一规则 + IP 60 秒内最多记一条，避免被刷接口时把 SecurityEvents 写爆；不写完整路径/凭据。
                var throttleKey = $"{rule.Name}:{clientInfo.IpAddress ?? "unknown"}";
                if (ShouldRecordRateLimit(throttleKey))
                {
                    await securityEvents.RecordAsync(
                        SecurityEventTypes.RateLimited, null, clientInfo.IpAddress, rule.Name, context.RequestAborted);
                }
                return;
            }

            context.Response.Headers["X-RateLimit-Remaining"] = result.Remaining.ToString();
            await _next(context);
        }

        /// <summary>
        /// 是否为可免除限流的 SSR 内部只读请求（B11）。
        /// 条件：已配置非空令牌 + 方法为 GET/HEAD + 请求头 <c>X-SSR-Internal-Token</c> 单值且
        /// 与配置等长、常量时间相等 + 路径不属于 /api/admin、/api/auth
        /// （令牌即使泄露，也不能绕过后台/认证读取的限流）。非 /api 路径本就不受限流影响。
        /// </summary>
        internal static bool IsTrustedSsrReadRequest(HttpRequest request, string? configuredToken)
        {
            if (string.IsNullOrWhiteSpace(configuredToken)) return false;
            if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)) return false;

            if (request.Path.StartsWithSegments("/api/admin", StringComparison.OrdinalIgnoreCase)
                || request.Path.StartsWithSegments("/api/auth", StringComparison.OrdinalIgnoreCase))
                return false;

            return SsrTokenValidator.IsValid(request, configuredToken);
        }

        /// <summary>按配置顺序匹配第一条规则（命中即停，因此专用规则必须排在通用规则之前）。</summary>
        internal static RateLimitRule? MatchRule(PathString path, string method, List<RateLimitRule> rules)
        {
            foreach (var rule in rules)
            {
                if (!string.IsNullOrEmpty(rule.PathPrefix) &&
                    !path.StartsWithSegments(rule.PathPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.IsNullOrEmpty(rule.Method) &&
                    !method.Equals(rule.Method, StringComparison.OrdinalIgnoreCase))
                    continue;

                return rule;
            }
            return null;
        }

        private static string BuildBucketKey(HttpRequest request, RateLimitRule rule, string? clientIp)
        {
            var identity = rule.Granularity.ToLowerInvariant() switch
            {
                "global" => "global",
                "endpoint" => $"{request.Method}:{request.Path.Value}",
                _ => clientIp ?? "unknown", // 默认 Ip 粒度
            };
            return $"blog:ratelimit:{rule.Name}:{identity}";
        }

        private static bool ShouldRecordRateLimit(string key)
        {
            var now = DateTimeOffset.UtcNow;
            if (LastRateLimitRecorded.Count > 5000)
            {
                foreach (var pair in LastRateLimitRecorded)
                {
                    if (now - pair.Value > RateLimitRecordWindow)
                        LastRateLimitRecorded.TryRemove(pair.Key, out _);
                }
            }
            if (LastRateLimitRecorded.TryGetValue(key, out var last) && now - last < RateLimitRecordWindow)
                return false;
            LastRateLimitRecorded[key] = now;
            return true;
        }
    }
}
