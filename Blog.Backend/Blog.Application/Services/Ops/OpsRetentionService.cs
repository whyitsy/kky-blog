using Blog.Application.Interfaces;

namespace Blog.Application.Services.Ops
{
    public sealed record OpsRetentionResult(
        int RequestMetricsDeleted,
        int SecurityEventsDeleted,
        int SeoRouteEventsDeleted,
        int AuditLogsDeleted,
        DateTimeOffset RequestMetricsCutoff,
        DateTimeOffset SecurityEventsCutoff,
        DateTimeOffset SeoRouteEventsCutoff,
        DateTimeOffset AuditLogsCutoff);

    /// <summary>
    /// Phase 3 数据保留清理：请求指标 180 天、安全事件 180 天（原始 IP 随行删除）、
    /// SSR 路由事件 90 天、操作审计 180 天。幂等、可重入，由后台任务周期运行。
    /// </summary>
    public sealed class OpsRetentionService
    {
        private readonly IOpsRetentionStore _store;
        private readonly AnalyticsOptions _options;
        private readonly TimeProvider _timeProvider;

        public OpsRetentionService(IOpsRetentionStore store, AnalyticsOptions options, TimeProvider timeProvider)
        {
            _store = store;
            _options = options;
            _timeProvider = timeProvider;
        }

        public async Task<OpsRetentionResult> RunOnceAsync(CancellationToken cancellationToken = default)
        {
            var now = _timeProvider.GetUtcNow();
            var requestCutoff = now.AddDays(-_options.RequestMetricsRetentionDays);
            var securityCutoff = now.AddDays(-_options.SecurityEventsRetentionDays);
            var seoCutoff = now.AddDays(-_options.SeoRouteEventsRetentionDays);
            var auditCutoff = now.AddDays(-_options.AuditLogRetentionDays);

            return new OpsRetentionResult(
                await _store.DeleteRequestMetricsOlderThanAsync(requestCutoff, cancellationToken),
                await _store.DeleteSecurityEventsOlderThanAsync(securityCutoff, cancellationToken),
                await _store.DeleteSeoRouteEventsOlderThanAsync(seoCutoff, cancellationToken),
                await _store.DeleteAuditLogsOlderThanAsync(auditCutoff, cancellationToken),
                requestCutoff, securityCutoff, seoCutoff, auditCutoff);
        }
    }
}
