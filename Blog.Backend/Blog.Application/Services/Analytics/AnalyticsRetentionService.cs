using Blog.Application.Interfaces;
using Blog.Domain.IRepository;

namespace Blog.Application.Services.Analytics
{
    /// <summary>保留清理结果（供后台任务记日志摘要，不含任何事件内容/IP）</summary>
    public sealed record AnalyticsRetentionResult(int Deleted, DateTimeOffset Cutoff);

    /// <summary>
    /// 事件保留清理：删除早于 <c>now - RetentionDays</c>（默认 730 天）的事件，原始 IP 随行一起删除
    /// （原始 IP 与事件同生命周期，不做 30 天清空）。幂等、可重入、分批删除，避免长事务。
    /// 时间通过 <see cref="TimeProvider"/> 注入以便测试时间边界。
    /// </summary>
    public sealed class AnalyticsRetentionService
    {
        private readonly IAnalyticsEventRepository _events;
        private readonly AnalyticsOptions _options;
        private readonly TimeProvider _timeProvider;

        public AnalyticsRetentionService(
            IAnalyticsEventRepository events,
            AnalyticsOptions options,
            TimeProvider timeProvider)
        {
            _events = events;
            _options = options;
            _timeProvider = timeProvider;
        }

        public async Task<AnalyticsRetentionResult> RunOnceAsync(CancellationToken cancellationToken = default)
        {
            var cutoff = _timeProvider.GetUtcNow().AddDays(-_options.RetentionDays);
            var batchSize = _options.RetentionBatchSize;
            var total = 0;

            // 单批删除 batchSize 行，直到某批不足一批为止；并发清理/写入都不会破坏幂等性
            while (true)
            {
                var deleted = await _events.DeleteOlderThanAsync(cutoff, batchSize, cancellationToken);
                total += deleted;
                if (deleted < batchSize) break;
            }

            return new AnalyticsRetentionResult(total, cutoff);
        }
    }
}
