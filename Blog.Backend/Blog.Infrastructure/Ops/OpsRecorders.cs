using Blog.Application.Interfaces;
using Blog.Domain.Entities;
using Blog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Blog.Infrastructure.Ops
{
    /// <summary>请求指标写入：按小时桶 + 来源/路由/方法/状态做 PostgreSQL upsert（批量安全）。</summary>
    public sealed class RequestMetricsRecorder : IRequestMetricsRecorder
    {
        private readonly BlogDbContext _context;
        private readonly ILogger<RequestMetricsRecorder> _logger;

        public RequestMetricsRecorder(BlogDbContext context, ILogger<RequestMetricsRecorder> logger)
        {
            _context = context;
            _logger = logger;
        }

        public Task RecordAsync(RequestMetricSample sample, CancellationToken cancellationToken = default) =>
            RecordBatchAsync([sample], cancellationToken);

        public async Task RecordBatchAsync(IReadOnlyList<RequestMetricSample> samples, CancellationToken cancellationToken = default)
        {
            if (samples.Count == 0) return;
            try
            {
                foreach (var raw in samples)
                {
                    if (raw.Count <= 0) continue;
                    var source = Truncate(raw.Source, 20) ?? "webapi";
                    var route = Truncate(raw.Route, 200) ?? "unknown";
                    var method = (Truncate(raw.Method, 10) ?? "GET").ToUpperInvariant();
                    var bucket = new DateTimeOffset(raw.BucketStart.Year, raw.BucketStart.Month, raw.BucketStart.Day,
                        raw.BucketStart.Hour, 0, 0, TimeSpan.Zero);
                    var status = raw.Status is >= 100 and <= 599 ? raw.Status : 500;
                    var maxDuration = Math.Max(0, raw.MaxDurationMs);
                    var totalDuration = Math.Max(0L, raw.TotalDurationMs);

                    await _context.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT INTO "RequestMetrics" ("BucketStart", "Source", "Route", "Method", "Status", "Count", "TotalDurationMs", "MaxDurationMs")
                        VALUES ({bucket}, {source}, {route}, {method}, {status}, {raw.Count}, {totalDuration}, {maxDuration})
                        ON CONFLICT ("BucketStart", "Source", "Route", "Method", "Status") DO UPDATE SET
                            "Count" = "RequestMetrics"."Count" + EXCLUDED."Count",
                            "TotalDurationMs" = "RequestMetrics"."TotalDurationMs" + EXCLUDED."TotalDurationMs",
                            "MaxDurationMs" = GREATEST("RequestMetrics"."MaxDurationMs", EXCLUDED."MaxDurationMs")
                        """, cancellationToken);
                }
            }
            catch (Exception ex)
            {
                // 指标写入失败不能影响主请求；只记录异常类型/摘要，不记录原始路径/IP。
                _logger.LogWarning(ex, "RequestMetrics 写入失败，已忽略本批 {Count} 条", samples.Count);
            }
        }

        internal static string? Truncate(string? value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var trimmed = value.Trim();
            return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
        }
    }

    /// <summary>安全事件写入：只写事件类型/可选账号 Id/IP/短说明，不写邮箱、密码或请求体。</summary>
    public sealed class SecurityEventRecorder : ISecurityEventRecorder
    {
        private readonly BlogDbContext _context;
        private readonly ILogger<SecurityEventRecorder> _logger;

        public SecurityEventRecorder(BlogDbContext context, ILogger<SecurityEventRecorder> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task RecordAsync(string eventType, Guid? accountId, string? ipAddress, string? detail, CancellationToken cancellationToken = default)
        {
            try
            {
                _context.SecurityEvents.Add(new SecurityEvent
                {
                    OccurredAt = DateTimeOffset.UtcNow,
                    EventType = RequestMetricsRecorder.Truncate(eventType, 40) ?? "unknown",
                    AccountId = accountId,
                    IpAddress = RequestMetricsRecorder.Truncate(ipAddress, 45),
                    Detail = RequestMetricsRecorder.Truncate(detail, 200),
                });
                await _context.SaveChangesAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "SecurityEvents 写入失败（事件类型 {EventType}），已忽略", eventType);
            }
        }
    }

    /// <summary>SSR 失败/重定向事件写入（仅 301/404/410；路径去 query/fragment，不含 IP/UA）。</summary>
    public sealed class SeoRouteEventRecorder : ISeoRouteEventRecorder
    {
        private readonly BlogDbContext _context;
        private readonly ILogger<SeoRouteEventRecorder> _logger;

        public SeoRouteEventRecorder(BlogDbContext context, ILogger<SeoRouteEventRecorder> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task RecordBatchAsync(IReadOnlyList<SeoRouteEventSample> samples, CancellationToken cancellationToken = default)
        {
            var valid = samples
                .Where(s => s.Status is 301 or 404 or 410)
                .Take(200)
                .Select(s => new SeoRouteEvent
                {
                    OccurredAt = s.OccurredAt.ToUniversalTime(),
                    Path = NormalizePath(s.Path),
                    Status = s.Status,
                    RedirectTo = NormalizeRedirect(s.RedirectTo),
                    Source = RequestMetricsRecorder.Truncate(s.Source, 20) ?? "ssr",
                    IsBot = s.IsBot,
                })
                .ToList();
            if (valid.Count == 0) return;
            try
            {
                _context.SeoRouteEvents.AddRange(valid);
                await _context.SaveChangesAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "SeoRouteEvents 写入失败，已忽略本批 {Count} 条", valid.Count);
            }
        }

        private static string NormalizePath(string? path)
        {
            var value = (path ?? "/").Trim();
            var cut = value.IndexOfAny(['?', '#']);
            if (cut >= 0) value = value[..cut];
            if (!value.StartsWith('/')) value = "/" + value;
            return value.Length <= 500 ? value : value[..500];
        }

        private static string? NormalizeRedirect(string? redirectTo)
        {
            if (string.IsNullOrWhiteSpace(redirectTo)) return null;
            var value = redirectTo.Trim();
            var cut = value.IndexOfAny(['?', '#']);
            if (cut >= 0) value = value[..cut];
            return value.Length <= 500 ? value : value[..500];
        }
    }

    /// <summary>管理操作审计写入：成功的管理写操作，不记录请求体/凭据。</summary>
    public sealed class AuditLogRecorder : IAuditLogRecorder
    {
        private readonly BlogDbContext _context;
        private readonly ILogger<AuditLogRecorder> _logger;

        public AuditLogRecorder(BlogDbContext context, ILogger<AuditLogRecorder> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task RecordAsync(Guid? actorUserId, string action, string targetType, string? targetId, string summary, CancellationToken cancellationToken = default)
        {
            if (!actorUserId.HasValue) return;
            try
            {
                _context.AuditLogs.Add(new AuditLog
                {
                    OccurredAt = DateTimeOffset.UtcNow,
                    ActorUserId = actorUserId,
                    Action = RequestMetricsRecorder.Truncate(action, 100) ?? "unknown",
                    TargetType = RequestMetricsRecorder.Truncate(targetType, 50) ?? "unknown",
                    TargetId = RequestMetricsRecorder.Truncate(targetId, 200),
                    Summary = RequestMetricsRecorder.Truncate(summary, 500) ?? string.Empty,
                });
                await _context.SaveChangesAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "AuditLogs 写入失败（动作 {Action}），已忽略", action);
            }
        }
    }
}
