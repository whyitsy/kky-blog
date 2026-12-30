namespace Blog.Application.Interfaces
{
    /// <summary>Phase 3 运维/安全表的保留清理（按时间删除过期行，包含原始 IP 随行删除）。</summary>
    public interface IOpsRetentionStore
    {
        Task<int> DeleteRequestMetricsOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default);
        Task<int> DeleteSecurityEventsOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default);
        Task<int> DeleteSeoRouteEventsOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default);
        Task<int> DeleteAuditLogsOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default);
    }
}
