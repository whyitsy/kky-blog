using Blog.Application.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Blog.Infrastructure.Persistence.Repositories
{
    /// <summary>Phase 3 运维/安全表的保留清理（PostgreSQL ExecuteDelete，按时间批量删除过期行）。</summary>
    public sealed class OpsRetentionStore : IOpsRetentionStore
    {
        private readonly BlogDbContext _context;

        public OpsRetentionStore(BlogDbContext context)
        {
            _context = context;
        }

        public Task<int> DeleteRequestMetricsOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default) =>
            _context.RequestMetrics.Where(e => e.BucketStart < cutoff).ExecuteDeleteAsync(cancellationToken);

        public Task<int> DeleteSecurityEventsOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default) =>
            _context.SecurityEvents.Where(e => e.OccurredAt < cutoff).ExecuteDeleteAsync(cancellationToken);

        public Task<int> DeleteSeoRouteEventsOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default) =>
            _context.SeoRouteEvents.Where(e => e.OccurredAt < cutoff).ExecuteDeleteAsync(cancellationToken);

        public Task<int> DeleteAuditLogsOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default) =>
            _context.AuditLogs.Where(e => e.OccurredAt < cutoff).ExecuteDeleteAsync(cancellationToken);
    }
}
