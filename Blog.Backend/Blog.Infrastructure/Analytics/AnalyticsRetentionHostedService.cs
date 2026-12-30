using Blog.Application.Interfaces;
using Blog.Application.Services.Analytics;
using Blog.Application.Services.Ops;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Blog.Infrastructure.Analytics
{
    /// <summary>
    /// 后台保留清理任务：启动后立即运行一次，之后按 <c>Analytics:RetentionIntervalMinutes</c>
    /// （默认 6 小时）周期运行；删除超过 730 天的事件（原始 IP 随行删除）。
    /// 幂等、可重入、分批删除；失败只记日志并在下个周期重试，不影响主站。
    /// </summary>
    public sealed class AnalyticsRetentionHostedService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly AnalyticsOptions _options;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<AnalyticsRetentionHostedService> _logger;

        public AnalyticsRetentionHostedService(
            IServiceScopeFactory scopeFactory,
            AnalyticsOptions options,
            TimeProvider timeProvider,
            ILogger<AnalyticsRetentionHostedService> logger)
        {
            _scopeFactory = scopeFactory;
            _options = options;
            _timeProvider = timeProvider;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await RunOnceSafelyAsync(stoppingToken);

            var interval = TimeSpan.FromMinutes(_options.RetentionIntervalMinutes);
            using var timer = new PeriodicTimer(interval, _timeProvider);
            try
            {
                while (await timer.WaitForNextTickAsync(stoppingToken))
                {
                    await RunOnceSafelyAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // 宿主停止
            }
        }

        private async Task RunOnceSafelyAsync(CancellationToken cancellationToken)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var retention = scope.ServiceProvider.GetRequiredService<AnalyticsRetentionService>();
                var result = await retention.RunOnceAsync(cancellationToken);
                if (result.Deleted > 0)
                {
                    // 只记录数量与截止时间，不记录事件内容/IP
                    _logger.LogInformation(
                        "Analytics 保留清理：删除 {Deleted} 条早于 {Cutoff:o} 的事件（原始 IP 随事件一并删除）",
                        result.Deleted, result.Cutoff);
                }
                else
                {
                    _logger.LogDebug("Analytics 保留清理：无过期事件（cutoff {Cutoff:o}）", result.Cutoff);
                }

                var opsRetention = scope.ServiceProvider.GetRequiredService<OpsRetentionService>();
                var ops = await opsRetention.RunOnceAsync(cancellationToken);
                if (ops.RequestMetricsDeleted + ops.SecurityEventsDeleted + ops.SeoRouteEventsDeleted + ops.AuditLogsDeleted > 0)
                {
                    _logger.LogInformation(
                        "Ops 保留清理：RequestMetrics {RequestMetrics} / SecurityEvents {SecurityEvents} / SeoRouteEvents {SeoRouteEvents} / AuditLogs {AuditLogs}",
                        ops.RequestMetricsDeleted, ops.SecurityEventsDeleted, ops.SeoRouteEventsDeleted, ops.AuditLogsDeleted);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // 宿主停止
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Analytics 保留清理失败，将在下个周期重试");
            }
        }
    }
}
