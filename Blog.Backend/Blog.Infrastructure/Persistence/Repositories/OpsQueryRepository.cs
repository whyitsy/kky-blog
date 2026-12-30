using Blog.Application.Interfaces;
using Blog.Application.Services.Dashboard;
using Blog.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Blog.Infrastructure.Persistence.Repositories
{
    /// <summary>
    /// Phase 3 运维与安全数据查询：请求指标 / 安全事件 / SSR 路由事件 / 操作审计。
    /// 全部只读投影；安全事件返回保留期内的完整 IP，仅由 AdminOnly 接口调用且不得缓存或写入日志。
    /// </summary>
    public sealed class OpsQueryRepository : IOpsQueryRepository
    {
        private const int TopLimit = 10;
        private const int RecentSecurityEvents = 20;

        private readonly BlogDbContext _context;

        public OpsQueryRepository(BlogDbContext context)
        {
            _context = context;
        }

        public async Task<OpsRequestMetricsDto> GetRequestMetricsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, string timezone, int retentionDays,
            CancellationToken cancellationToken = default)
        {
            var rows = await _context.RequestMetrics.AsNoTracking()
                .Where(m => m.BucketStart >= fromUtc && m.BucketStart < toUtc)
                .ToListAsync(cancellationToken);

            var totalRequests = rows.Sum(r => r.Count);
            var clientErrors = rows.Where(r => IsClientError(r.Status)).Sum(r => r.Count);
            var serverErrors = rows.Where(r => IsServerError(r.Status)).Sum(r => r.Count);
            var rateLimited = rows.Where(r => r.Status == 429).Sum(r => r.Count);
            var totalDuration = rows.Sum(r => r.TotalDurationMs);
            var maxDuration = rows.Count == 0 ? 0 : rows.Max(r => r.MaxDurationMs);
            var averageDuration = totalRequests > 0
                ? Math.Round(totalDuration / (double)totalRequests, 1)
                : 0;

            var tz = ResolveTimeZone(timezone);
            var trend = rows
                .GroupBy(r => TimeZoneInfo.ConvertTime(r.BucketStart, tz).ToString("yyyy-MM-dd"))
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new OpsRequestTrendDto(
                    g.Key,
                    g.Sum(r => r.Count),
                    g.Where(r => IsClientError(r.Status)).Sum(r => r.Count),
                    g.Where(r => IsServerError(r.Status)).Sum(r => r.Count),
                    g.Where(r => r.Status == 429).Sum(r => r.Count)))
                .ToList();

            var routeGroups = rows
                .GroupBy(r => new { r.Source, r.Route, r.Method })
                .Select(g => ToRouteDto(g.Key.Source, g.Key.Route, g.Key.Method, g.ToList()))
                .ToList();

            var topRoutes = routeGroups
                .OrderByDescending(r => r.Requests)
                .ThenBy(r => r.Route, StringComparer.Ordinal)
                .ThenBy(r => r.Method, StringComparer.Ordinal)
                .Take(TopLimit)
                .ToList();
            var slowRoutes = routeGroups
                .OrderByDescending(r => r.MaxDurationMs)
                .ThenByDescending(r => r.AverageDurationMs)
                .ThenBy(r => r.Route, StringComparer.Ordinal)
                .ThenBy(r => r.Method, StringComparer.Ordinal)
                .Take(TopLimit)
                .ToList();

            return new OpsRequestMetricsDto(
                totalRequests,
                clientErrors,
                serverErrors,
                rateLimited,
                averageDuration,
                maxDuration,
                trend,
                topRoutes,
                slowRoutes,
                retentionDays);
        }

        public async Task<OpsSecurityEventsDto> GetSecurityEventsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, int retentionDays,
            CancellationToken cancellationToken = default)
        {
            var events = await _context.SecurityEvents.AsNoTracking()
                .Where(e => e.OccurredAt >= fromUtc && e.OccurredAt < toUtc)
                .OrderByDescending(e => e.OccurredAt)
                .ThenByDescending(e => e.Id)
                .ToListAsync(cancellationToken);

            var topIps = events
                .Where(e => !string.IsNullOrWhiteSpace(e.IpAddress))
                .GroupBy(e => e.IpAddress!)
                .Select(g => new OpsSecurityIpDto(
                    g.Key,
                    g.Count(),
                    g.Max(e => e.OccurredAt),
                    g.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id).First().EventType))
                .OrderByDescending(i => i.EventCount)
                .ThenByDescending(i => i.LastSeenAt)
                .Take(TopLimit)
                .ToList();

            return new OpsSecurityEventsDto(
                events.Count,
                events.Count(e => e.EventType == "login_failed"),
                events.Count(e => e.EventType == "rate_limited"),
                topIps,
                events.Take(RecentSecurityEvents).Select(ToSecurityEventDto).ToList(),
                retentionDays);
        }

        public async Task<SeoRouteEventsDto> GetSeoRouteEventsAsync(
            DateTimeOffset? fromUtc, DateTimeOffset? toUtc, int retentionDays, int recentLimit,
            CancellationToken cancellationToken = default)
        {
            var query = _context.SeoRouteEvents.AsNoTracking().AsQueryable();
            if (fromUtc.HasValue) query = query.Where(e => e.OccurredAt >= fromUtc.Value);
            if (toUtc.HasValue) query = query.Where(e => e.OccurredAt < toUtc.Value);

            var total = await query.CountAsync(cancellationToken);
            var redirects = await query.CountAsync(e => e.Status == 301, cancellationToken);
            var notFound = await query.CountAsync(e => e.Status == 404, cancellationToken);
            var gone = await query.CountAsync(e => e.Status == 410, cancellationToken);
            var recent = await query
                .OrderByDescending(e => e.OccurredAt)
                .ThenByDescending(e => e.Id)
                .Take(Math.Clamp(recentLimit, 1, 200))
                .Select(e => new SeoRouteEventDto(e.Id, e.OccurredAt, e.Path, e.Status, e.RedirectTo, e.Source, e.IsBot))
                .ToListAsync(cancellationToken);

            return new SeoRouteEventsDto(total, redirects, notFound, gone, recent, retentionDays);
        }

        public async Task<OpsAuditLogsDto> GetAuditLogsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, int retentionDays, int recentLimit,
            CancellationToken cancellationToken = default)
        {
            var query = _context.AuditLogs.AsNoTracking()
                .Where(e => e.OccurredAt >= fromUtc && e.OccurredAt < toUtc);
            var total = await query.CountAsync(cancellationToken);
            var rows = await query
                .OrderByDescending(e => e.OccurredAt)
                .ThenByDescending(e => e.Id)
                .Take(Math.Clamp(recentLimit, 1, 200))
                .ToListAsync(cancellationToken);

            var actorIds = rows.Where(r => r.ActorUserId.HasValue).Select(r => r.ActorUserId!.Value).Distinct().ToList();
            var emails = actorIds.Count == 0
                ? new Dictionary<Guid, string>()
                : await _context.Users.IgnoreQueryFilters().AsNoTracking()
                    .Where(u => actorIds.Contains(u.Id))
                    .ToDictionaryAsync(u => u.Id, u => u.Email, cancellationToken);

            var recent = rows.Select(r => new OpsAuditLogDto(
                r.Id,
                r.OccurredAt,
                r.ActorUserId,
                r.ActorUserId.HasValue && emails.TryGetValue(r.ActorUserId.Value, out var email) ? email : null,
                r.Action,
                r.TargetType,
                r.TargetId,
                r.Summary)).ToList();

            return new OpsAuditLogsDto(total, recent, retentionDays);
        }

        private static OpsRequestRouteDto ToRouteDto(string source, string route, string method, List<RequestMetric> rows)
        {
            var requests = rows.Sum(r => r.Count);
            var totalDuration = rows.Sum(r => r.TotalDurationMs);
            return new OpsRequestRouteDto(
                source,
                route,
                method,
                requests,
                rows.Where(r => IsClientError(r.Status)).Sum(r => r.Count),
                rows.Where(r => IsServerError(r.Status)).Sum(r => r.Count),
                rows.Where(r => r.Status == 429).Sum(r => r.Count),
                requests > 0 ? Math.Round(totalDuration / (double)requests, 1) : 0,
                rows.Count == 0 ? 0 : rows.Max(r => r.MaxDurationMs));
        }

        private static OpsSecurityEventDto ToSecurityEventDto(SecurityEvent e) =>
            new(e.Id, e.OccurredAt, e.EventType, e.AccountId, e.IpAddress, e.Detail);

        private static bool IsClientError(int status) => status >= 400 && status < 500 && status != 429;
        private static bool IsServerError(int status) => status >= 500;

        private static TimeZoneInfo ResolveTimeZone(string timezone)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(timezone) ? "Asia/Shanghai" : timezone);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                return TimeZoneInfo.Utc;
            }
        }
    }
}
