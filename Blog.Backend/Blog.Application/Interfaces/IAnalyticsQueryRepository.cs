using Blog.Application.Services.Analytics;

namespace Blog.Application.Interfaces
{
    /// <summary>聚合查询阈值（来自 <see cref="AnalyticsOptions"/>，全部以参数传入 SQL）</summary>
    public sealed record AnalyticsQueryThresholds(
        int ValidReadDwellMs,
        int ValidReadScrollPercent,
        int ReadCompleteScrollPercent,
        int SessionGapSeconds);

    /// <summary>趋势粒度：范围 ≤ 90 天按日，否则按周（ISO 周，周一开始）</summary>
    public enum AnalyticsTrendGranularity
    {
        Day,
        Week,
    }

    /// <summary>数据范围：最早事件时间（全表）与当前区间是否有事件</summary>
    public sealed record AnalyticsDataBounds(DateTimeOffset? DataSince, bool HasData);

    /// <summary>区间汇总（用于 KPI 与环比）</summary>
    public sealed record AnalyticsPeriodSummary(
        int Pv,
        int Uv,
        int Sessions,
        int PostOpens,
        int ValidReads,
        int ReadsCompleted,
        int SearchCount);

    /// <summary>趋势桶行（Bucket 为站点时区的日/周起始日）</summary>
    public sealed record AnalyticsTrendRow(
        DateOnly Bucket,
        int Pv,
        int Uv,
        int Sessions,
        int PostOpens,
        int ValidReads,
        int ReadsCompleted);

    /// <summary>通用分桶维度（映射到固定列名，不接受外部输入）</summary>
    public enum AnalyticsBreakdownKind
    {
        SourceType,
        SearchEngine,
        Social,
        ReferrerHost,
        DeviceType,
        Browser,
        Os,
    }

    /// <summary>地域维度</summary>
    public enum AnalyticsGeoLevel
    {
        Country,
        Region,
        City,
    }

    public sealed record AnalyticsGeoRow(string? Country, string? Region, string? City, int Pv, int Uv);

    public sealed record AnalyticsNewVsReturningRow(int NewVisitors, int ReturningVisitors);

    public sealed record AnalyticsActiveHourRow(int Weekday, int Hour, int Pv);

    public sealed record AnalyticsDwellBucketCount(int Index, int Count);

    public sealed record AnalyticsDwellStatsRow(double? MedianMs, double? AverageMs);

    public sealed record AnalyticsSearchStatsRow(
        int TotalSearches,
        int SearchesWithResults,
        int ZeroResultSearches,
        int SearchesWithClick);

    public sealed record AnalyticsTopQueryRow(string Query, int Count, int ZeroResultCount);

    public sealed record AnalyticsQueryCountRow(string Query, int Count);

    public sealed record AnalyticsRecentSearchRow(
        Guid? SearchId,
        string Query,
        int? ResultCount,
        DateTimeOffset OccurredAt,
        string? Path);

    /// <summary>
    /// 访问事件的只读聚合查询（参数化原生 SQL）。
    /// 所有方法的时间参数均为 UTC 边界 [fromUtc, toUtc)，按站点时区分组时把时区名作为参数传入。
    /// 除访问明细外，其余统计一律排除 <c>IsBot = true</c> 的事件。
    /// </summary>
    public interface IAnalyticsQueryRepository
    {
        Task<AnalyticsDataBounds> GetDataBoundsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default);

        Task<AnalyticsPeriodSummary> GetSummaryAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, AnalyticsQueryThresholds thresholds,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<AnalyticsTrendRow>> GetTrendAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, string timezone, AnalyticsTrendGranularity granularity,
            AnalyticsQueryThresholds thresholds, CancellationToken cancellationToken = default);

        Task<IReadOnlyList<AnalyticsTopPostDto>> GetTopPostsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, AnalyticsQueryThresholds thresholds, int limit,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<AnalyticsSourceBreakdownDto>> GetSourceBreakdownAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default);

        Task<IReadOnlyList<AnalyticsBreakdownDto>> GetBreakdownAsync(
            AnalyticsBreakdownKind kind, DateTimeOffset fromUtc, DateTimeOffset toUtc, int limit,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<AnalyticsCampaignDto>> GetCampaignsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, int limit, CancellationToken cancellationToken = default);

        Task<AnalyticsBotStatsDto> GetBotStatsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default);

        Task<IReadOnlyList<AnalyticsGeoRow>> GetGeoAsync(
            AnalyticsGeoLevel level, DateTimeOffset fromUtc, DateTimeOffset toUtc, int limit,
            CancellationToken cancellationToken = default);

        Task<AnalyticsNewVsReturningRow> GetNewVsReturningAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, DateTimeOffset historyFromUtc,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<AnalyticsActiveHourRow>> GetActiveHoursAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, string timezone, CancellationToken cancellationToken = default);

        Task<IReadOnlyList<AnalyticsDwellBucketCount>> GetDwellBucketsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default);

        Task<AnalyticsDwellStatsRow> GetValidReadDwellStatsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, AnalyticsQueryThresholds thresholds,
            CancellationToken cancellationToken = default);

        Task<AnalyticsSearchStatsRow> GetSearchStatsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default);

        Task<IReadOnlyList<AnalyticsTopQueryRow>> GetTopQueriesAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, int limit, CancellationToken cancellationToken = default);

        Task<IReadOnlyList<AnalyticsQueryCountRow>> GetZeroResultQueriesAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, int limit, CancellationToken cancellationToken = default);

        Task<IReadOnlyList<AnalyticsRecentSearchRow>> GetRecentSearchesAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, int limit, CancellationToken cancellationToken = default);

        Task<(int Total, IReadOnlyList<AnalyticsVisitItemDto> Items)> GetVisitsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, string? pathPrefix, string? sourceType,
            int page, int pageSize, CancellationToken cancellationToken = default);
    }
}
