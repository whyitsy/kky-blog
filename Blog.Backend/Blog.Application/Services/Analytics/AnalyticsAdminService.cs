using Blog.Application.Common;
using Blog.Application.Common.Exceptions;
using Blog.Application.Interfaces;

namespace Blog.Application.Services.Analytics
{
    /// <summary>
    /// 后台分析查询编排。
    ///
    /// <para><b>口径（与 docs/数据分析与图表方案.md §2.3 一致）</b>：</para>
    /// <list type="bullet">
    ///   <item>PV：非机器人 <c>page_view</c> 事件数（去重由前端同标签 30s + 服务端 EventId 幂等负责）。</item>
    ///   <item>UV：区间内非机器人事件去重 VisitorId 数（不跨日相加）。</item>
    ///   <item>会话：按 (VisitorId, 事件间隔 &gt; 30 分钟) 在查询时计算；不落库 SessionId。</item>
    ///   <item>文章打开：<c>target_type = post</c> 的 page_view；有效阅读：有同 ViewId 的 page_leave 且
    ///         dwell ≥ 10s 或 scroll ≥ 25%；读完：scroll ≥ 90%。</item>
    ///   <item>有效阅读/读完/漏斗都按**文章**（target_type=post）计，因此打开 ≥ 有效阅读 ≥ 读完。</item>
    ///   <item>时区：日期边界与日/周/小时分桶使用站点时区（默认 Asia/Shanghai）。</item>
    /// </list>
    /// </summary>
    public sealed class AnalyticsAdminService : IAnalyticsAdminService
    {
        private static readonly string[] DwellBucketLabels =
        [
            "<10s", "10-30s", "30-60s", "1-3min", "3-5min", ">=5min",
        ];

        private static readonly int[] DwellBucketMinMs = [0, 10_000, 30_000, 60_000, 180_000, 300_000];
        private static readonly int?[] DwellBucketMaxMs = [9_999, 29_999, 59_999, 179_999, 299_999, null];

        private readonly IAnalyticsQueryRepository _query;
        private readonly ICacheService _cache;
        private readonly AnalyticsOptions _options;
        private readonly TimeProvider _timeProvider;

        public AnalyticsAdminService(
            IAnalyticsQueryRepository query,
            ICacheService cache,
            AnalyticsOptions options,
            TimeProvider timeProvider)
        {
            _query = query;
            _cache = cache;
            _options = options;
            _timeProvider = timeProvider;
        }

        private TimeSpan CacheTtl => TimeSpan.FromSeconds(_options.CacheTtlSeconds);

        private AnalyticsQueryThresholds Thresholds => new(
            _options.ValidReadDwellMs,
            _options.ValidReadScrollPercent,
            _options.ReadCompleteScrollPercent,
            _options.SessionGapMinutes * 60);

        private AnalyticsDateRange ParseRange(string? from, string? to) =>
            AnalyticsDateRange.Parse(from, to, _options, _timeProvider.GetUtcNow());

        // ------------------------------------------------------------------ overview

        public async Task<AnalyticsOverviewDto> GetOverviewAsync(
            string? from, string? to, CancellationToken cancellationToken = default)
        {
            var range = ParseRange(from, to);
            return await _cache.GetOrCreateAsync(
                CacheKeys.AnalyticsOverview(range.From, range.To, range.Timezone),
                token => BuildOverviewAsync(range, token),
                CacheTtl,
                cacheNull: false,
                cancellationToken) ?? throw new InvalidOperationException("overview 聚合结果为空");
        }

        private async Task<AnalyticsOverviewDto> BuildOverviewAsync(AnalyticsDateRange range, CancellationToken ct)
        {
            var thresholds = Thresholds;
            var bounds = await _query.GetDataBoundsAsync(range.FromUtc, range.ToUtc, ct);
            var dataSince = FormatDataSince(range, bounds.DataSince);

            var summary = await _query.GetSummaryAsync(range.FromUtc, range.ToUtc, thresholds, ct);

            // 对比期可用：最早事件必须早于/等于上一周期起始日（历史足够覆盖）
            var comparisonAvailable = bounds.DataSince is not null
                                      && range.ToLocalDate(bounds.DataSince.Value) <= range.PreviousFrom;
            AnalyticsPeriodSummary? previous = comparisonAvailable
                ? await _query.GetSummaryAsync(range.PreviousFromUtc, range.PreviousToUtc, thresholds, ct)
                : null;

            var granularity = range.Days <= 90
                ? AnalyticsTrendGranularity.Day
                : AnalyticsTrendGranularity.Week;
            var trendRows = await _query.GetTrendAsync(
                range.FromUtc, range.ToUtc, range.Timezone, granularity, thresholds, ct);
            var trend = BuildTrend(range, bounds, dataSince, granularity, trendRows);

            var topPosts = await _query.GetTopPostsAsync(
                range.FromUtc, range.ToUtc, thresholds, _options.TopN, ct);
            var sources = await _query.GetSourceBreakdownAsync(range.FromUtc, range.ToUtc, ct);

            return new AnalyticsOverviewDto(
                range.ToDto(),
                range.Timezone,
                dataSince,
                bounds.HasData,
                comparisonAvailable,
                comparisonAvailable ? range.ToPreviousDto() : null,
                BuildMetrics(summary, previous),
                BuildRates(summary),
                granularity == AnalyticsTrendGranularity.Day ? "day" : "week",
                trend,
                topPosts,
                sources);
        }

        private static List<AnalyticsMetricDto> BuildMetrics(AnalyticsPeriodSummary current, AnalyticsPeriodSummary? previous)
        {
            (string Key, double Value, double? Previous)[] rows =
            [
                ("pv", current.Pv, previous?.Pv),
                ("uv", current.Uv, previous?.Uv),
                ("sessions", current.Sessions, previous?.Sessions),
                ("postOpens", current.PostOpens, previous?.PostOpens),
                ("validReads", current.ValidReads, previous?.ValidReads),
                ("readsCompleted", current.ReadsCompleted, previous?.ReadsCompleted),
                ("searchCount", current.SearchCount, previous?.SearchCount),
            ];

            var metrics = new List<AnalyticsMetricDto>(rows.Length);
            foreach (var (key, value, previousValue) in rows)
            {
                double? delta = null;
                if (previousValue is not null && previousValue.Value != 0)
                    delta = Math.Round((value - previousValue.Value) / previousValue.Value * 100, 1);
                metrics.Add(new AnalyticsMetricDto(key, value, previousValue, delta));
            }
            return metrics;
        }

        private static AnalyticsRatesDto BuildRates(AnalyticsPeriodSummary summary) => new(
            summary.PostOpens > 0 ? RoundRatio((double)summary.ValidReads / summary.PostOpens) : null,
            summary.PostOpens > 0 ? RoundRatio((double)summary.ReadsCompleted / summary.PostOpens) : null);

        private static List<AnalyticsTrendPointDto> BuildTrend(
            AnalyticsDateRange range,
            AnalyticsDataBounds bounds,
            string? dataSince,
            AnalyticsTrendGranularity granularity,
            IReadOnlyList<AnalyticsTrendRow> rows)
        {
            if (!bounds.HasData || bounds.DataSince is null || dataSince is null)
                return [];

            var dataSinceDate = range.ToLocalDate(bounds.DataSince.Value);
            var start = dataSinceDate > range.From ? dataSinceDate : range.From;

            var byBucket = rows.ToDictionary(r => r.Bucket);
            var result = new List<AnalyticsTrendPointDto>();

            if (granularity == AnalyticsTrendGranularity.Day)
            {
                for (var date = start; date <= range.To; date = date.AddDays(1))
                {
                    result.Add(ToTrendPoint(date, byBucket.GetValueOrDefault(date)));
                }
                return result;
            }

            // 周桶：周一为起点（ISO 周）
            var weekStart = StartOfWeek(start);
            var lastWeek = StartOfWeek(range.To);
            for (var week = weekStart; week <= lastWeek; week = week.AddDays(7))
            {
                result.Add(ToTrendPoint(week, byBucket.GetValueOrDefault(week)));
            }
            return result;
        }

        private static AnalyticsTrendPointDto ToTrendPoint(DateOnly bucket, AnalyticsTrendRow? row) =>
            new(
                AnalyticsDateRange.Format(bucket),
                row?.Pv ?? 0,
                row?.Uv ?? 0,
                row?.Sessions ?? 0,
                row?.PostOpens ?? 0,
                row?.ValidReads ?? 0,
                row?.ReadsCompleted ?? 0);

        private static DateOnly StartOfWeek(DateOnly date)
        {
            var offset = ((int)date.DayOfWeek + 6) % 7; // Monday=0 … Sunday=6
            return date.AddDays(-offset);
        }

        // ------------------------------------------------------------------ traffic

        public async Task<AnalyticsTrafficDto> GetTrafficAsync(
            string? from, string? to, CancellationToken cancellationToken = default)
        {
            var range = ParseRange(from, to);
            return await _cache.GetOrCreateAsync(
                CacheKeys.AnalyticsTraffic(range.From, range.To, range.Timezone),
                token => BuildTrafficAsync(range, token),
                CacheTtl,
                cacheNull: false,
                cancellationToken) ?? throw new InvalidOperationException("traffic 聚合结果为空");
        }

        private async Task<AnalyticsTrafficDto> BuildTrafficAsync(AnalyticsDateRange range, CancellationToken ct)
        {
            var bounds = await _query.GetDataBoundsAsync(range.FromUtc, range.ToUtc, ct);
            var sources = await _query.GetSourceBreakdownAsync(range.FromUtc, range.ToUtc, ct);
            var searchEngines = await _query.GetBreakdownAsync(
                AnalyticsBreakdownKind.SearchEngine, range.FromUtc, range.ToUtc, _options.TopN, ct);
            var social = await _query.GetBreakdownAsync(
                AnalyticsBreakdownKind.Social, range.FromUtc, range.ToUtc, _options.TopN, ct);
            var referrers = await _query.GetBreakdownAsync(
                AnalyticsBreakdownKind.ReferrerHost, range.FromUtc, range.ToUtc, _options.TopN, ct);
            var campaigns = await _query.GetCampaignsAsync(
                range.FromUtc, range.ToUtc, _options.TopN, ct);
            var bots = await _query.GetBotStatsAsync(range.FromUtc, range.ToUtc, ct);

            return new AnalyticsTrafficDto(
                range.ToDto(),
                range.Timezone,
                FormatDataSince(range, bounds.DataSince),
                bounds.HasData,
                sources,
                searchEngines,
                social,
                referrers,
                campaigns,
                bots);
        }

        // ------------------------------------------------------------------ audience

        public async Task<AnalyticsAudienceDto> GetAudienceAsync(
            string? from, string? to, CancellationToken cancellationToken = default)
        {
            var range = ParseRange(from, to);
            return await _cache.GetOrCreateAsync(
                CacheKeys.AnalyticsAudience(range.From, range.To, range.Timezone),
                token => BuildAudienceAsync(range, token),
                CacheTtl,
                cacheNull: false,
                cancellationToken) ?? throw new InvalidOperationException("audience 聚合结果为空");
        }

        private async Task<AnalyticsAudienceDto> BuildAudienceAsync(AnalyticsDateRange range, CancellationToken ct)
        {
            var thresholds = Thresholds;
            var bounds = await _query.GetDataBoundsAsync(range.FromUtc, range.ToUtc, ct);

            var devices = await _query.GetBreakdownAsync(
                AnalyticsBreakdownKind.DeviceType, range.FromUtc, range.ToUtc, _options.TopN, ct);
            var browsers = await _query.GetBreakdownAsync(
                AnalyticsBreakdownKind.Browser, range.FromUtc, range.ToUtc, _options.TopN, ct);
            var os = await _query.GetBreakdownAsync(
                AnalyticsBreakdownKind.Os, range.FromUtc, range.ToUtc, _options.TopN, ct);

            var countries = await _query.GetGeoAsync(
                AnalyticsGeoLevel.Country, range.FromUtc, range.ToUtc, _options.TopN, ct);
            var regions = await _query.GetGeoAsync(
                AnalyticsGeoLevel.Region, range.FromUtc, range.ToUtc, _options.TopN, ct);
            var cities = await _query.GetGeoAsync(
                AnalyticsGeoLevel.City, range.FromUtc, range.ToUtc, _options.TopN, ct);

            var historyFrom = range.From.AddDays(-_options.NewVisitorWindowDays);
            var newVsReturning = await _query.GetNewVsReturningAsync(
                range.FromUtc, range.ToUtc, range.LocalDateToUtc(historyFrom), ct);
            var newVsReturningDto = BuildNewVsReturning(range, bounds, historyFrom, newVsReturning);

            var activeHourRows = await _query.GetActiveHoursAsync(
                range.FromUtc, range.ToUtc, range.Timezone, ct);
            var activeHours = BuildActiveHours(activeHourRows);

            var dwellCounts = await _query.GetDwellBucketsAsync(range.FromUtc, range.ToUtc, ct);
            var dwellBuckets = BuildDwellBuckets(dwellCounts);

            var summary = await _query.GetSummaryAsync(range.FromUtc, range.ToUtc, thresholds, ct);
            var funnel = new AnalyticsReadingFunnelDto(
                summary.PostOpens,
                summary.ValidReads,
                summary.ReadsCompleted,
                summary.PostOpens > 0 ? RoundRatio((double)summary.ValidReads / summary.PostOpens) : null,
                summary.PostOpens > 0 ? RoundRatio((double)summary.ReadsCompleted / summary.PostOpens) : null);

            var dwellStats = await _query.GetValidReadDwellStatsAsync(range.FromUtc, range.ToUtc, thresholds, ct);

            return new AnalyticsAudienceDto(
                range.ToDto(),
                range.Timezone,
                FormatDataSince(range, bounds.DataSince),
                bounds.HasData,
                devices,
                browsers,
                os,
                new AnalyticsGeoDto(
                    countries.Select(g => new AnalyticsGeoCountryDto(g.Country, g.Pv, g.Uv)).ToList(),
                    regions.Select(g => new AnalyticsGeoRegionDto(g.Country, g.Region, g.Pv, g.Uv)).ToList(),
                    cities.Select(g => new AnalyticsGeoCityDto(g.Country, g.Region, g.City, g.Pv, g.Uv)).ToList()),
                newVsReturningDto,
                activeHours,
                dwellBuckets,
                funnel,
                dwellStats.MedianMs is null ? null : Math.Round(dwellStats.MedianMs.Value, 0),
                dwellStats.AverageMs is null ? null : Math.Round(dwellStats.AverageMs.Value, 0));
        }

        private AnalyticsNewVsReturningDto BuildNewVsReturning(
            AnalyticsDateRange range,
            AnalyticsDataBounds bounds,
            DateOnly historyFrom,
            AnalyticsNewVsReturningRow row)
        {
            var total = row.NewVisitors + row.ReturningVisitors;
            var ratio = total > 0 ? RoundRatio((double)row.NewVisitors / total) : (double?)null;
            var fullHistoryAvailable = bounds.DataSince is not null
                                       && range.ToLocalDate(bounds.DataSince.Value) <= historyFrom;
            return new AnalyticsNewVsReturningDto(
                row.NewVisitors,
                row.ReturningVisitors,
                ratio,
                _options.NewVisitorWindowDays,
                fullHistoryAvailable);
        }

        private static List<AnalyticsActiveHourDto> BuildActiveHours(IReadOnlyList<AnalyticsActiveHourRow> rows)
        {
            var map = new Dictionary<(int Weekday, int Hour), int>();
            foreach (var row in rows)
                map[(row.Weekday, row.Hour)] = row.Pv;

            var result = new List<AnalyticsActiveHourDto>(7 * 24);
            for (var weekday = 1; weekday <= 7; weekday++)
            {
                for (var hour = 0; hour < 24; hour++)
                {
                    result.Add(new AnalyticsActiveHourDto(
                        weekday, hour, map.GetValueOrDefault((weekday, hour))));
                }
            }
            return result;
        }

        private static List<AnalyticsDwellBucketDto> BuildDwellBuckets(IReadOnlyList<AnalyticsDwellBucketCount> rows)
        {
            var map = rows.ToDictionary(r => r.Index, r => r.Count);
            var result = new List<AnalyticsDwellBucketDto>(DwellBucketLabels.Length);
            for (var i = 0; i < DwellBucketLabels.Length; i++)
            {
                result.Add(new AnalyticsDwellBucketDto(
                    DwellBucketLabels[i],
                    DwellBucketMinMs[i],
                    DwellBucketMaxMs[i],
                    map.GetValueOrDefault(i)));
            }
            return result;
        }

        // ------------------------------------------------------------------ search

        public async Task<AnalyticsSearchDto> GetSearchAsync(
            string? from, string? to, CancellationToken cancellationToken = default)
        {
            var range = ParseRange(from, to);
            return await _cache.GetOrCreateAsync(
                CacheKeys.AnalyticsSearch(range.From, range.To, range.Timezone),
                token => BuildSearchAsync(range, token),
                CacheTtl,
                cacheNull: false,
                cancellationToken) ?? throw new InvalidOperationException("search 聚合结果为空");
        }

        private async Task<AnalyticsSearchDto> BuildSearchAsync(AnalyticsDateRange range, CancellationToken ct)
        {
            var bounds = await _query.GetDataBoundsAsync(range.FromUtc, range.ToUtc, ct);
            var stats = await _query.GetSearchStatsAsync(range.FromUtc, range.ToUtc, ct);
            var topQueries = await _query.GetTopQueriesAsync(range.FromUtc, range.ToUtc, _options.TopN, ct);
            var zeroResultQueries = await _query.GetZeroResultQueriesAsync(
                range.FromUtc, range.ToUtc, _options.TopN, ct);
            var recentSearches = await _query.GetRecentSearchesAsync(
                range.FromUtc, range.ToUtc, _options.TopN, ct);

            var zeroResultRate = stats.TotalSearches > 0
                ? RoundRatio((double)stats.ZeroResultSearches / stats.TotalSearches)
                : (double?)null;
            var clickRate = stats.SearchesWithResults > 0
                ? RoundRatio((double)stats.SearchesWithClick / stats.SearchesWithResults)
                : (double?)null;

            return new AnalyticsSearchDto(
                range.ToDto(),
                range.Timezone,
                FormatDataSince(range, bounds.DataSince),
                bounds.HasData,
                stats.TotalSearches,
                stats.SearchesWithResults,
                stats.ZeroResultSearches,
                zeroResultRate,
                stats.SearchesWithClick,
                clickRate,
                topQueries.Select(q => new AnalyticsTopQueryDto(q.Query, q.Count, q.ZeroResultCount)).ToList(),
                zeroResultQueries.Select(q => new AnalyticsQueryCountDto(q.Query, q.Count)).ToList(),
                recentSearches.Select(s => new AnalyticsRecentSearchDto(
                    s.SearchId, s.Query, s.ResultCount, s.OccurredAt, s.Path)).ToList());
        }

        // ------------------------------------------------------------------ visits

        public async Task<AnalyticsVisitsDto> GetVisitsAsync(
            string? from, string? to, string? path, string? source, int page, int pageSize,
            CancellationToken cancellationToken = default)
        {
            var range = ParseRange(from, to);

            if (page < 1)
                throw new BusinessException("page 必须大于等于 1", ErrorCodes.InvalidArgument);
            if (pageSize < 1 || pageSize > _options.MaxPageSize)
                throw new BusinessException($"pageSize 必须在 1 到 {_options.MaxPageSize} 之间", ErrorCodes.InvalidArgument);

            string? pathPrefix = null;
            if (!string.IsNullOrWhiteSpace(path))
            {
                pathPrefix = path.Trim();
                if (!pathPrefix.StartsWith('/') || pathPrefix.Length > 500 || pathPrefix.Any(char.IsControl))
                    throw new BusinessException("path 过滤条件必须以 / 开头且不超过 500 字符", ErrorCodes.InvalidArgument);
            }

            string? sourceFilter = null;
            if (!string.IsNullOrWhiteSpace(source))
            {
                sourceFilter = source.Trim().ToLowerInvariant();
                if (!AnalyticsSourceTypes.All.Contains(sourceFilter))
                    throw new BusinessException("source 过滤条件不合法", ErrorCodes.InvalidArgument);
            }

            var bounds = await _query.GetDataBoundsAsync(range.FromUtc, range.ToUtc, cancellationToken);
            var (total, items) = await _query.GetVisitsAsync(
                range.FromUtc, range.ToUtc, pathPrefix, sourceFilter, page, pageSize, cancellationToken);

            return new AnalyticsVisitsDto(
                range.ToDto(),
                range.Timezone,
                FormatDataSince(range, bounds.DataSince),
                bounds.HasData,
                page,
                pageSize,
                total,
                items);
        }

        // ------------------------------------------------------------------ helpers

        private static string? FormatDataSince(AnalyticsDateRange range, DateTimeOffset? dataSince) =>
            dataSince is null ? null : AnalyticsDateRange.Format(range.ToLocalDate(dataSince.Value));

        private static double RoundRatio(double value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);
    }
}
