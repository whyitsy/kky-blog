using System.Text.Json;

namespace Blog.Application.Services.Analytics
{
    /// <summary>查询区间（站点时区的自然日，闭区间）</summary>
    public sealed record AnalyticsRangeDto(string From, string To, string Timezone);

    /// <summary>采集端点响应：accepted + rejected 恒等于请求事件条数（重复 EventId 按幂等成功计入 accepted）</summary>
    public sealed record AnalyticsCollectResultDto(int Accepted, int Rejected);

    /// <summary>KPI 项：value 为本期值；previous/deltaPercent 在历史不足时为 null</summary>
    public sealed record AnalyticsMetricDto(string Key, double Value, double? Previous, double? DeltaPercent);

    /// <summary>比率类指标（分母为 0 时为 null，避免展示误导性的 0%）</summary>
    public sealed record AnalyticsRatesDto(double? ValidReadRate, double? ReadCompleteRate);

    /// <summary>趋势桶。date 为日桶的日期或周桶的周一日期（站点时区）</summary>
    public sealed record AnalyticsTrendPointDto(
        string Date,
        int Pv,
        int Uv,
        int Sessions,
        int PostOpens,
        int ValidReads,
        int ReadsCompleted);

    /// <summary>Top 文章（按有效阅读优先、打开次数次之排序；标题从当前 Posts 表读取）</summary>
    public sealed record AnalyticsTopPostDto(
        Guid? PostId,
        string? Slug,
        string Title,
        int Opens,
        int ValidReads,
        int ReadsCompleted);

    /// <summary>来源结构（page_view 非机器人）</summary>
    public sealed record AnalyticsSourceBreakdownDto(string SourceType, int Pv, int Uv);

    /// <summary>通用维度分桶（key 可为 null 表示未知）</summary>
    public sealed record AnalyticsBreakdownDto(string? Key, int Pv, int Uv);

    /// <summary>UTM 活动</summary>
    public sealed record AnalyticsCampaignDto(string? UtmSource, string? UtmMedium, string? UtmCampaign, int Pv, int Uv);

    /// <summary>机器人占比（基于 page_view）</summary>
    public sealed record AnalyticsBotStatsDto(int BotPageViews, int HumanPageViews, double? BotRatio);

    /// <summary>总览：KPI + 趋势 + Top 文章 + 来源结构</summary>
    public sealed record AnalyticsOverviewDto(
        AnalyticsRangeDto Range,
        string Timezone,
        string? DataSince,
        bool HasData,
        bool ComparisonAvailable,
        AnalyticsRangeDto? PreviousRange,
        IReadOnlyList<AnalyticsMetricDto> Metrics,
        AnalyticsRatesDto Rates,
        string TrendGranularity,
        IReadOnlyList<AnalyticsTrendPointDto> Trend,
        IReadOnlyList<AnalyticsTopPostDto> TopPosts,
        IReadOnlyList<AnalyticsSourceBreakdownDto> Sources);

    /// <summary>流量：来源、搜索引擎/社交/外链、UTM、机器人占比</summary>
    public sealed record AnalyticsTrafficDto(
        AnalyticsRangeDto Range,
        string Timezone,
        string? DataSince,
        bool HasData,
        IReadOnlyList<AnalyticsSourceBreakdownDto> Sources,
        IReadOnlyList<AnalyticsBreakdownDto> TopSearchEngines,
        IReadOnlyList<AnalyticsBreakdownDto> TopSocial,
        IReadOnlyList<AnalyticsBreakdownDto> TopReferrers,
        IReadOnlyList<AnalyticsCampaignDto> Campaigns,
        AnalyticsBotStatsDto Bots);

    /// <summary>地域分桶</summary>
    public sealed record AnalyticsGeoDto(
        IReadOnlyList<AnalyticsGeoCountryDto> Countries,
        IReadOnlyList<AnalyticsGeoRegionDto> Regions,
        IReadOnlyList<AnalyticsGeoCityDto> Cities);

    public sealed record AnalyticsGeoCountryDto(string? Country, int Pv, int Uv);

    public sealed record AnalyticsGeoRegionDto(string? Country, string? Region, int Pv, int Uv);

    public sealed record AnalyticsGeoCityDto(string? Country, string? Region, string? City, int Pv, int Uv);

    /// <summary>
    /// 新/回访。fullHistoryAvailable=false 表示 dataSince 晚于 from-180 天，
    /// 新访客判定「基于已记录历史」，前端应据此标注。
    /// </summary>
    public sealed record AnalyticsNewVsReturningDto(
        int NewVisitors,
        int ReturningVisitors,
        double? NewRatio,
        int WindowDays,
        bool FullHistoryAvailable);

    /// <summary>活跃时段（星期 × 小时，站点时区；weekday 1=周一 … 7=周日）</summary>
    public sealed record AnalyticsActiveHourDto(int Weekday, int Hour, int Pv);

    /// <summary>阅读时长分桶</summary>
    public sealed record AnalyticsDwellBucketDto(string Bucket, int MinMs, int? MaxMs, int Count);

    /// <summary>阅读漏斗（嵌套：打开 ≥ 有效阅读 ≥ 读完）</summary>
    public sealed record AnalyticsReadingFunnelDto(
        int Opens,
        int ValidReads,
        int ReadsCompleted,
        double? ValidReadRate,
        double? ReadCompleteRate);

    /// <summary>读者页签</summary>
    public sealed record AnalyticsAudienceDto(
        AnalyticsRangeDto Range,
        string Timezone,
        string? DataSince,
        bool HasData,
        IReadOnlyList<AnalyticsBreakdownDto> Devices,
        IReadOnlyList<AnalyticsBreakdownDto> Browsers,
        IReadOnlyList<AnalyticsBreakdownDto> Os,
        AnalyticsGeoDto Geo,
        AnalyticsNewVsReturningDto NewVsReturning,
        IReadOnlyList<AnalyticsActiveHourDto> ActiveHours,
        IReadOnlyList<AnalyticsDwellBucketDto> DwellBuckets,
        AnalyticsReadingFunnelDto ReadingFunnel,
        double? ValidReadDwellMedianMs,
        double? ValidReadDwellAverageMs);

    /// <summary>搜索页签</summary>
    public sealed record AnalyticsSearchDto(
        AnalyticsRangeDto Range,
        string Timezone,
        string? DataSince,
        bool HasData,
        int TotalSearches,
        int SearchesWithResults,
        int ZeroResultSearches,
        double? ZeroResultRate,
        int SearchesWithClick,
        double? ClickRate,
        IReadOnlyList<AnalyticsTopQueryDto> TopQueries,
        IReadOnlyList<AnalyticsQueryCountDto> ZeroResultQueries,
        IReadOnlyList<AnalyticsRecentSearchDto> RecentSearches);

    public sealed record AnalyticsTopQueryDto(string Query, int Count, int ZeroResultCount);

    public sealed record AnalyticsQueryCountDto(string Query, int Count);

    public sealed record AnalyticsRecentSearchDto(
        Guid? SearchId,
        string Query,
        int? ResultCount,
        DateTimeOffset OccurredAt,
        string? Path);

    /// <summary>访问明细分页</summary>
    public sealed record AnalyticsVisitsDto(
        AnalyticsRangeDto Range,
        string Timezone,
        string? DataSince,
        bool HasData,
        int Page,
        int PageSize,
        int Total,
        IReadOnlyList<AnalyticsVisitItemDto> Items);

    /// <summary>
    /// 访问明细单行。AdminOnly 专属：包含原始 IP（按裁定与事件同周期保留，仅管理员可见，不导出、不写日志）。
    /// </summary>
    public sealed record AnalyticsVisitItemDto(
        long Id,
        Guid EventId,
        string EventType,
        DateTimeOffset OccurredAt,
        DateTimeOffset? ClientAt,
        Guid? ViewId,
        Guid VisitorId,
        string RouteName,
        string? TargetType,
        Guid? TargetId,
        string? TargetSlug,
        string? Path,
        Guid? SearchId,
        string SourceType,
        string? SourceDetail,
        string? ReferrerHost,
        string? ReferrerUrl,
        string? UtmSource,
        string? UtmMedium,
        string? UtmCampaign,
        string? UtmTerm,
        string? UtmContent,
        string DeviceType,
        string Browser,
        string Os,
        bool IsBot,
        string? IpAddress,
        string? Country,
        string? Region,
        string? City,
        int? DwellMs,
        short? MaxScrollPercent,
        JsonElement? Properties);
}
