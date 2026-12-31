using Blog.Application.Services.Dashboard;

namespace Blog.Application.Interfaces
{
    /// <summary>
    /// Phase 3 运维与安全数据源查询：请求指标、安全事件、SSR 路由事件、操作审计。
    /// 与匿名事件表分开；安全事件完整 IP 只允许 AdminOnly 查询，调用方不得缓存该结果或写入日志。
    /// </summary>
    public interface IOpsQueryRepository
    {
        Task<OpsRequestMetricsDto> GetRequestMetricsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, string timezone, int retentionDays,
            CancellationToken cancellationToken = default);

        Task<OpsSecurityEventsDto> GetSecurityEventsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, int retentionDays,
            CancellationToken cancellationToken = default);

        Task<SeoRouteEventsDto> GetSeoRouteEventsAsync(
            DateTimeOffset? fromUtc, DateTimeOffset? toUtc, int retentionDays, int recentLimit,
            CancellationToken cancellationToken = default);

        Task<OpsAuditLogsDto> GetAuditLogsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, int retentionDays, int recentLimit,
            CancellationToken cancellationToken = default);
    }
}
