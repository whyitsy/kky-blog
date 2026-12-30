namespace Blog.Application.Interfaces
{
    /// <summary>请求指标样本（WebApi 中间件按请求产生；SSR 内部接口批量上报）。</summary>
    public sealed record RequestMetricSample(
        DateTimeOffset BucketStart,
        string Source,
        string Route,
        string Method,
        int Status,
        int Count,
        long TotalDurationMs,
        int MaxDurationMs);

    /// <summary>SSR 路由事件样本（301/404/410；不含 query/IP/UA）。</summary>
    public sealed record SeoRouteEventSample(
        DateTimeOffset OccurredAt,
        string Path,
        int Status,
        string? RedirectTo,
        string Source,
        bool? IsBot);

    public interface IRequestMetricsRecorder
    {
        Task RecordAsync(RequestMetricSample sample, CancellationToken cancellationToken = default);
        Task RecordBatchAsync(IReadOnlyList<RequestMetricSample> samples, CancellationToken cancellationToken = default);
    }

    public interface ISeoRouteEventRecorder
    {
        Task RecordBatchAsync(IReadOnlyList<SeoRouteEventSample> samples, CancellationToken cancellationToken = default);
    }

    public interface ISecurityEventRecorder
    {
        Task RecordAsync(string eventType, Guid? accountId, string? ipAddress, string? detail, CancellationToken cancellationToken = default);
    }

    public interface IAuditLogRecorder
    {
        Task RecordAsync(Guid? actorUserId, string action, string targetType, string? targetId, string summary, CancellationToken cancellationToken = default);
    }
}
