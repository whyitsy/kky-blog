using System.Data;
using System.Data.Common;
using System.Text.Json;
using Blog.Application.Interfaces;
using Blog.Application.Services.Analytics;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Blog.Infrastructure.Persistence.Repositories
{
    /// <summary>
    /// 访问事件聚合查询：全部为参数化原生 SQL（时间范围、时区、阈值、分页全部走参数）。
    ///
    /// <para>统一口径：除访问明细外，一律排除机器人（<c>IsBot = true</c>）；
    /// 有效阅读/读完/漏斗按文章（<c>TargetType = post</c>）并通过相同 <c>ViewId</c> + <c>VisitorId</c>
    /// 的 <c>page_leave</c> 计算，保证打开 ≥ 有效阅读 ≥ 读完的嵌套关系。</para>
    /// </summary>
    public class AnalyticsQueryRepository : IAnalyticsQueryRepository
    {
        private readonly BlogDbContext _context;

        public AnalyticsQueryRepository(BlogDbContext context)
        {
            _context = context;
        }

        // ------------------------------------------------------------------ bounds / summary

        public async Task<AnalyticsDataBounds> GetDataBoundsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default)
        {
            const string sql = """
                SELECT
                    (SELECT MIN("OccurredAt") FROM "AnalyticsEvents") AS data_since,
                    EXISTS (
                        SELECT 1 FROM "AnalyticsEvents"
                        WHERE "OccurredAt" >= @from AND "OccurredAt" < @to
                    ) AS has_data
                """;

            var rows = await QueryAsync(sql, p =>
            {
                p.Add(Tz("from", fromUtc));
                p.Add(Tz("to", toUtc));
            }, r => new AnalyticsDataBounds(ReadNullableUtc(r, 0), r.GetBoolean(1)), cancellationToken);
            return rows.Single();
        }

        public async Task<AnalyticsPeriodSummary> GetSummaryAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, AnalyticsQueryThresholds thresholds,
            CancellationToken cancellationToken = default)
        {
            const string sql = """
                WITH base AS (
                    SELECT "Id", "VisitorId", "OccurredAt", "EventType", "TargetType", "ViewId", "SearchId"
                    FROM "AnalyticsEvents"
                    WHERE NOT "IsBot" AND "OccurredAt" >= @from AND "OccurredAt" < @to
                ),
                ordered AS (
                    SELECT "VisitorId", "OccurredAt",
                           LAG("OccurredAt") OVER (PARTITION BY "VisitorId" ORDER BY "OccurredAt", "Id") AS prev_at
                    FROM base
                ),
                counts AS (
                    SELECT
                        COUNT(*) FILTER (WHERE "EventType" = 'page_view')::int AS pv,
                        COUNT(DISTINCT "VisitorId")::int AS uv,
                        COUNT(*) FILTER (WHERE "EventType" = 'page_view' AND "TargetType" = 'post')::int AS post_opens,
                        COUNT(DISTINCT "SearchId") FILTER (WHERE "EventType" = 'search_submit')::int AS search_count
                    FROM base
                ),
                session_stats AS (
                    SELECT COUNT(*) FILTER (
                        WHERE prev_at IS NULL OR EXTRACT(EPOCH FROM ("OccurredAt" - prev_at)) > @gap_seconds
                    )::int AS sessions
                    FROM ordered
                ),
                views AS (
                    SELECT "ViewId", "VisitorId"
                    FROM base
                    WHERE "EventType" = 'page_view' AND "TargetType" = 'post' AND "ViewId" IS NOT NULL
                ),
                leaves AS (
                    SELECT "ViewId", "VisitorId", "DwellMs", "MaxScrollPercent"
                    FROM "AnalyticsEvents"
                    WHERE "EventType" = 'page_leave' AND NOT "IsBot"
                      AND "OccurredAt" >= @from AND "OccurredAt" < @to AND "ViewId" IS NOT NULL
                ),
                reads AS (
                    SELECT v."ViewId",
                           BOOL_OR(l."DwellMs" >= @dwell_ms OR l."MaxScrollPercent" >= @scroll_pct) AS valid_read,
                           BOOL_OR(l."MaxScrollPercent" >= @complete_pct) AS completed
                    FROM views v
                    JOIN leaves l ON l."ViewId" = v."ViewId" AND l."VisitorId" = v."VisitorId"
                    GROUP BY v."ViewId"
                )
                SELECT c.pv, c.uv, s.sessions, c.post_opens,
                       COALESCE((SELECT COUNT(*) FROM reads WHERE valid_read), 0)::int AS valid_reads,
                       COALESCE((SELECT COUNT(*) FROM reads WHERE completed), 0)::int AS reads_completed,
                       c.search_count
                FROM counts c CROSS JOIN session_stats s
                """;

            var rows = await QueryAsync(sql, p =>
            {
                AddRangeParameters(p, fromUtc, toUtc);
                p.Add(Int("gap_seconds", thresholds.SessionGapSeconds));
                p.Add(Int("dwell_ms", thresholds.ValidReadDwellMs));
                p.Add(Int("scroll_pct", thresholds.ValidReadScrollPercent));
                p.Add(Int("complete_pct", thresholds.ReadCompleteScrollPercent));
            }, r => new AnalyticsPeriodSummary(
                r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4),
                r.GetInt32(5), r.GetInt32(6)), cancellationToken);
            return rows.Single();
        }

        // ------------------------------------------------------------------ trend

        public async Task<IReadOnlyList<AnalyticsTrendRow>> GetTrendAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, string timezone, AnalyticsTrendGranularity granularity,
            AnalyticsQueryThresholds thresholds, CancellationToken cancellationToken = default)
        {
            // 粒度来自内部枚举（day/week），不来自用户输入；这里直接拼进 SQL 常量
            var unit = granularity == AnalyticsTrendGranularity.Day ? "day" : "week";
            var sql = $$"""
                WITH base AS (
                    SELECT "Id", "VisitorId", "OccurredAt", "EventType", "TargetType", "ViewId"
                    FROM "AnalyticsEvents"
                    WHERE NOT "IsBot" AND "OccurredAt" >= @from AND "OccurredAt" < @to
                ),
                ordered AS (
                    SELECT "Id", "VisitorId", "OccurredAt", "EventType", "TargetType", "ViewId",
                           LAG("OccurredAt") OVER (PARTITION BY "VisitorId" ORDER BY "OccurredAt", "Id") AS prev_at
                    FROM base
                ),
                events AS (
                    SELECT *,
                           date_trunc('{{unit}}', ("OccurredAt" AT TIME ZONE @tz))::date AS bucket
                    FROM ordered
                ),
                bucket_stats AS (
                    SELECT bucket,
                           COUNT(*) FILTER (WHERE "EventType" = 'page_view')::int AS pv,
                           COUNT(DISTINCT "VisitorId")::int AS uv,
                           COUNT(*) FILTER (WHERE "EventType" = 'page_view' AND "TargetType" = 'post')::int AS post_opens
                    FROM events
                    GROUP BY bucket
                ),
                session_stats AS (
                    SELECT bucket,
                           COUNT(*) FILTER (
                               WHERE prev_at IS NULL OR EXTRACT(EPOCH FROM ("OccurredAt" - prev_at)) > @gap_seconds
                           )::int AS sessions
                    FROM events
                    GROUP BY bucket
                ),
                views AS (
                    SELECT "ViewId", "VisitorId", bucket
                    FROM events
                    WHERE "EventType" = 'page_view' AND "TargetType" = 'post' AND "ViewId" IS NOT NULL
                ),
                leaves AS (
                    SELECT "ViewId", "VisitorId", "DwellMs", "MaxScrollPercent"
                    FROM "AnalyticsEvents"
                    WHERE "EventType" = 'page_leave' AND NOT "IsBot"
                      AND "OccurredAt" >= @from AND "OccurredAt" < @to AND "ViewId" IS NOT NULL
                ),
                reads AS (
                    SELECT v.bucket,
                           BOOL_OR(l."DwellMs" >= @dwell_ms OR l."MaxScrollPercent" >= @scroll_pct) AS valid_read,
                           BOOL_OR(l."MaxScrollPercent" >= @complete_pct) AS completed
                    FROM views v
                    JOIN leaves l ON l."ViewId" = v."ViewId" AND l."VisitorId" = v."VisitorId"
                    GROUP BY v."ViewId", v.bucket
                ),
                read_stats AS (
                    SELECT bucket,
                           COUNT(*) FILTER (WHERE valid_read)::int AS valid_reads,
                           COUNT(*) FILTER (WHERE completed)::int AS reads_completed
                    FROM reads
                    GROUP BY bucket
                )
                SELECT b.bucket, b.pv, b.uv, COALESCE(s.sessions, 0), b.post_opens,
                       COALESCE(r.valid_reads, 0), COALESCE(r.reads_completed, 0)
                FROM bucket_stats b
                LEFT JOIN session_stats s ON s.bucket = b.bucket
                LEFT JOIN read_stats r ON r.bucket = b.bucket
                ORDER BY b.bucket
                """;

            return await QueryAsync(sql, p =>
            {
                AddRangeParameters(p, fromUtc, toUtc);
                p.Add(Text("tz", timezone));
                p.Add(Int("gap_seconds", thresholds.SessionGapSeconds));
                p.Add(Int("dwell_ms", thresholds.ValidReadDwellMs));
                p.Add(Int("scroll_pct", thresholds.ValidReadScrollPercent));
                p.Add(Int("complete_pct", thresholds.ReadCompleteScrollPercent));
            }, r => new AnalyticsTrendRow(
                r.GetFieldValue<DateOnly>(0),
                r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5), r.GetInt32(6)),
                cancellationToken);
        }

        // ------------------------------------------------------------------ top posts

        public async Task<IReadOnlyList<AnalyticsTopPostDto>> GetTopPostsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, AnalyticsQueryThresholds thresholds, int limit,
            CancellationToken cancellationToken = default)
        {
            const string sql = """
                WITH views AS (
                    SELECT "ViewId", "VisitorId", "TargetId", "TargetSlug"
                    FROM "AnalyticsEvents"
                    WHERE "EventType" = 'page_view' AND NOT "IsBot" AND "TargetType" = 'post'
                      AND "ViewId" IS NOT NULL AND "OccurredAt" >= @from AND "OccurredAt" < @to
                      AND ("TargetId" IS NOT NULL OR "TargetSlug" IS NOT NULL)
                ),
                leaves AS (
                    SELECT "ViewId", "VisitorId", "DwellMs", "MaxScrollPercent"
                    FROM "AnalyticsEvents"
                    WHERE "EventType" = 'page_leave' AND NOT "IsBot"
                      AND "OccurredAt" >= @from AND "OccurredAt" < @to AND "ViewId" IS NOT NULL
                ),
                view_reads AS (
                    SELECT v."ViewId",
                           COALESCE(v."TargetId"::text, 'slug:' || COALESCE(v."TargetSlug", '')) AS post_key,
                           v."TargetId",
                           v."TargetSlug",
                           BOOL_OR(l."DwellMs" >= @dwell_ms OR l."MaxScrollPercent" >= @scroll_pct) AS valid_read,
                           BOOL_OR(l."MaxScrollPercent" >= @complete_pct) AS completed
                    FROM views v
                    LEFT JOIN leaves l ON l."ViewId" = v."ViewId" AND l."VisitorId" = v."VisitorId"
                    GROUP BY v."ViewId", v."TargetId", v."TargetSlug"
                ),
                agg AS (
                    SELECT post_key,
                           MAX("TargetId"::text)::uuid AS target_id,
                           MAX("TargetSlug") AS target_slug,
                           COUNT(*)::int AS opens,
                           COUNT(*) FILTER (WHERE valid_read)::int AS valid_reads,
                           COUNT(*) FILTER (WHERE completed)::int AS reads_completed
                    FROM view_reads
                    GROUP BY post_key
                )
                SELECT a.target_id,
                       a.target_slug,
                       COALESCE(p."Title", a.target_slug, '未知文章') AS title,
                       a.opens, a.valid_reads, a.reads_completed
                FROM agg a
                LEFT JOIN "Posts" p ON p."Id" = a.target_id AND NOT p."IsDeleted"
                ORDER BY a.valid_reads DESC, a.opens DESC, a.target_slug ASC NULLS LAST, a.target_id ASC NULLS LAST
                LIMIT @limit
                """;

            return await QueryAsync(sql, p =>
            {
                AddRangeParameters(p, fromUtc, toUtc);
                p.Add(Int("dwell_ms", thresholds.ValidReadDwellMs));
                p.Add(Int("scroll_pct", thresholds.ValidReadScrollPercent));
                p.Add(Int("complete_pct", thresholds.ReadCompleteScrollPercent));
                p.Add(Int("limit", limit));
            }, r => new AnalyticsTopPostDto(
                r.IsDBNull(0) ? null : r.GetGuid(0),
                r.IsDBNull(1) ? null : r.GetString(1),
                r.GetString(2),
                r.GetInt32(3), r.GetInt32(4), r.GetInt32(5)), cancellationToken);
        }

        // ------------------------------------------------------------------ sources / traffic

        public async Task<IReadOnlyList<AnalyticsSourceBreakdownDto>> GetSourceBreakdownAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default)
        {
            const string sql = """
                SELECT "SourceType", COUNT(*)::int AS pv, COUNT(DISTINCT "VisitorId")::int AS uv
                FROM "AnalyticsEvents"
                WHERE "EventType" = 'page_view' AND NOT "IsBot"
                  AND "OccurredAt" >= @from AND "OccurredAt" < @to
                GROUP BY "SourceType"
                ORDER BY pv DESC, "SourceType" ASC
                """;

            return await QueryAsync(sql, p => AddRangeParameters(p, fromUtc, toUtc),
                r => new AnalyticsSourceBreakdownDto(r.GetString(0), r.GetInt32(1), r.GetInt32(2)),
                cancellationToken);
        }

        public async Task<IReadOnlyList<AnalyticsBreakdownDto>> GetBreakdownAsync(
            AnalyticsBreakdownKind kind, DateTimeOffset fromUtc, DateTimeOffset toUtc, int limit,
            CancellationToken cancellationToken = default)
        {
            // 维度→固定列名映射（绝不拼接外部输入）
            var (keyExpression, extraFilter) = kind switch
            {
                AnalyticsBreakdownKind.SourceType => ("\"SourceType\"", string.Empty),
                AnalyticsBreakdownKind.SearchEngine => ("\"SourceDetail\"", "AND \"SourceType\" = 'search'"),
                AnalyticsBreakdownKind.Social => ("\"SourceDetail\"", "AND \"SourceType\" = 'social'"),
                AnalyticsBreakdownKind.ReferrerHost => ("\"ReferrerHost\"", "AND \"SourceType\" = 'referral'"),
                AnalyticsBreakdownKind.DeviceType => ("\"DeviceType\"", string.Empty),
                AnalyticsBreakdownKind.Browser => ("\"Browser\"", string.Empty),
                AnalyticsBreakdownKind.Os => ("\"Os\"", string.Empty),
                _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知的统计维度"),
            };

            var sql = $$"""
                SELECT {{keyExpression}} AS bucket_key,
                       COUNT(*)::int AS pv,
                       COUNT(DISTINCT "VisitorId")::int AS uv
                FROM "AnalyticsEvents"
                WHERE "EventType" = 'page_view' AND NOT "IsBot"
                  AND "OccurredAt" >= @from AND "OccurredAt" < @to {{extraFilter}}
                GROUP BY {{keyExpression}}
                ORDER BY pv DESC, bucket_key ASC NULLS LAST
                LIMIT @limit
                """;

            return await QueryAsync(sql, p =>
            {
                AddRangeParameters(p, fromUtc, toUtc);
                p.Add(Int("limit", limit));
            }, r => new AnalyticsBreakdownDto(
                r.IsDBNull(0) ? null : r.GetString(0), r.GetInt32(1), r.GetInt32(2)), cancellationToken);
        }

        public async Task<IReadOnlyList<AnalyticsCampaignDto>> GetCampaignsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, int limit, CancellationToken cancellationToken = default)
        {
            const string sql = """
                SELECT "UtmSource", "UtmMedium", "UtmCampaign",
                       COUNT(*)::int AS pv, COUNT(DISTINCT "VisitorId")::int AS uv
                FROM "AnalyticsEvents"
                WHERE "EventType" = 'page_view' AND NOT "IsBot" AND "SourceType" = 'campaign'
                  AND "OccurredAt" >= @from AND "OccurredAt" < @to
                GROUP BY "UtmSource", "UtmMedium", "UtmCampaign"
                ORDER BY pv DESC, "UtmSource" ASC NULLS LAST, "UtmMedium" ASC NULLS LAST,
                         "UtmCampaign" ASC NULLS LAST
                LIMIT @limit
                """;

            return await QueryAsync(sql, p =>
            {
                AddRangeParameters(p, fromUtc, toUtc);
                p.Add(Int("limit", limit));
            }, r => new AnalyticsCampaignDto(
                r.IsDBNull(0) ? null : r.GetString(0),
                r.IsDBNull(1) ? null : r.GetString(1),
                r.IsDBNull(2) ? null : r.GetString(2),
                r.GetInt32(3), r.GetInt32(4)), cancellationToken);
        }

        public async Task<AnalyticsBotStatsDto> GetBotStatsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default)
        {
            const string sql = """
                SELECT COUNT(*) FILTER (WHERE "IsBot")::int AS bot_pv,
                       COUNT(*) FILTER (WHERE NOT "IsBot")::int AS human_pv
                FROM "AnalyticsEvents"
                WHERE "EventType" = 'page_view'
                  AND "OccurredAt" >= @from AND "OccurredAt" < @to
                """;

            var rows = await QueryAsync(sql, p => AddRangeParameters(p, fromUtc, toUtc),
                r => new AnalyticsBotStatsDto(r.GetInt32(0), r.GetInt32(1), null), cancellationToken);
            var row = rows.Single();
            var total = row.BotPageViews + row.HumanPageViews;
            var ratio = total > 0
                ? Math.Round((double)row.BotPageViews / total, 4, MidpointRounding.AwayFromZero)
                : (double?)null;
            return row with { BotRatio = ratio };
        }

        // ------------------------------------------------------------------ audience

        public async Task<IReadOnlyList<AnalyticsGeoRow>> GetGeoAsync(
            AnalyticsGeoLevel level, DateTimeOffset fromUtc, DateTimeOffset toUtc, int limit,
            CancellationToken cancellationToken = default)
        {
            const string baseWhere =
                "\"EventType\" = 'page_view' AND NOT \"IsBot\" AND \"OccurredAt\" >= @from AND \"OccurredAt\" < @to";

            string sql;
            switch (level)
            {
                case AnalyticsGeoLevel.Country:
                    sql = $"""
                        SELECT "Country", NULL::text, NULL::text,
                               COUNT(*)::int AS pv, COUNT(DISTINCT "VisitorId")::int AS uv
                        FROM "AnalyticsEvents"
                        WHERE {baseWhere} AND "Country" IS NOT NULL
                        GROUP BY "Country"
                        ORDER BY pv DESC, "Country" ASC
                        LIMIT @limit
                        """;
                    break;
                case AnalyticsGeoLevel.Region:
                    sql = $"""
                        SELECT "Country", "Region", NULL::text,
                               COUNT(*)::int AS pv, COUNT(DISTINCT "VisitorId")::int AS uv
                        FROM "AnalyticsEvents"
                        WHERE {baseWhere} AND "Region" IS NOT NULL
                        GROUP BY "Country", "Region"
                        ORDER BY pv DESC, "Country" ASC NULLS LAST, "Region" ASC
                        LIMIT @limit
                        """;
                    break;
                case AnalyticsGeoLevel.City:
                    sql = $"""
                        SELECT "Country", "Region", "City",
                               COUNT(*)::int AS pv, COUNT(DISTINCT "VisitorId")::int AS uv
                        FROM "AnalyticsEvents"
                        WHERE {baseWhere} AND "City" IS NOT NULL
                        GROUP BY "Country", "Region", "City"
                        ORDER BY pv DESC, "Country" ASC NULLS LAST, "Region" ASC NULLS LAST, "City" ASC
                        LIMIT @limit
                        """;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(level), level, "未知的地域维度");
            }

            return await QueryAsync(sql, p =>
            {
                AddRangeParameters(p, fromUtc, toUtc);
                p.Add(Int("limit", limit));
            }, r => new AnalyticsGeoRow(
                r.IsDBNull(0) ? null : r.GetString(0),
                r.IsDBNull(1) ? null : r.GetString(1),
                r.IsDBNull(2) ? null : r.GetString(2),
                r.GetInt32(3), r.GetInt32(4)), cancellationToken);
        }

        public async Task<AnalyticsNewVsReturningRow> GetNewVsReturningAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, DateTimeOffset historyFromUtc,
            CancellationToken cancellationToken = default)
        {
            const string sql = """
                WITH range_visitors AS (
                    SELECT DISTINCT "VisitorId"
                    FROM "AnalyticsEvents"
                    WHERE NOT "IsBot" AND "OccurredAt" >= @from AND "OccurredAt" < @to
                ),
                prior AS (
                    SELECT DISTINCT "VisitorId"
                    FROM "AnalyticsEvents"
                    WHERE NOT "IsBot" AND "OccurredAt" >= @history_from AND "OccurredAt" < @from
                )
                SELECT
                    COUNT(*) FILTER (WHERE p."VisitorId" IS NULL)::int AS new_visitors,
                    COUNT(*) FILTER (WHERE p."VisitorId" IS NOT NULL)::int AS returning_visitors
                FROM range_visitors r
                LEFT JOIN prior p ON p."VisitorId" = r."VisitorId"
                """;

            var rows = await QueryAsync(sql, p =>
            {
                AddRangeParameters(p, fromUtc, toUtc);
                p.Add(Tz("history_from", historyFromUtc));
            }, r => new AnalyticsNewVsReturningRow(r.GetInt32(0), r.GetInt32(1)), cancellationToken);
            return rows.Single();
        }

        public async Task<IReadOnlyList<AnalyticsActiveHourRow>> GetActiveHoursAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, string timezone, CancellationToken cancellationToken = default)
        {
            const string sql = """
                SELECT EXTRACT(ISODOW FROM local_ts)::int AS weekday,
                       EXTRACT(HOUR FROM local_ts)::int AS hour,
                       COUNT(*)::int AS pv
                FROM (
                    SELECT ("OccurredAt" AT TIME ZONE @tz) AS local_ts
                    FROM "AnalyticsEvents"
                    WHERE "EventType" = 'page_view' AND NOT "IsBot"
                      AND "OccurredAt" >= @from AND "OccurredAt" < @to
                ) t
                GROUP BY 1, 2
                ORDER BY 1, 2
                """;

            return await QueryAsync(sql, p =>
            {
                AddRangeParameters(p, fromUtc, toUtc);
                p.Add(Text("tz", timezone));
            }, r => new AnalyticsActiveHourRow(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2)), cancellationToken);
        }

        public async Task<IReadOnlyList<AnalyticsDwellBucketCount>> GetDwellBucketsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default)
        {
            const string sql = """
                SELECT
                    CASE
                        WHEN "DwellMs" < 10000 THEN 0
                        WHEN "DwellMs" < 30000 THEN 1
                        WHEN "DwellMs" < 60000 THEN 2
                        WHEN "DwellMs" < 180000 THEN 3
                        WHEN "DwellMs" < 300000 THEN 4
                        ELSE 5
                    END AS bucket_index,
                    COUNT(*)::int AS bucket_count
                FROM "AnalyticsEvents"
                WHERE "EventType" = 'page_leave' AND NOT "IsBot"
                  AND "OccurredAt" >= @from AND "OccurredAt" < @to
                  AND "DwellMs" IS NOT NULL
                GROUP BY 1
                ORDER BY 1
                """;

            return await QueryAsync(sql, p => AddRangeParameters(p, fromUtc, toUtc),
                r => new AnalyticsDwellBucketCount(r.GetInt32(0), r.GetInt32(1)), cancellationToken);
        }

        public async Task<AnalyticsDwellStatsRow> GetValidReadDwellStatsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, AnalyticsQueryThresholds thresholds,
            CancellationToken cancellationToken = default)
        {
            const string sql = """
                WITH views AS (
                    SELECT "ViewId", "VisitorId"
                    FROM "AnalyticsEvents"
                    WHERE "EventType" = 'page_view' AND NOT "IsBot" AND "TargetType" = 'post'
                      AND "ViewId" IS NOT NULL AND "OccurredAt" >= @from AND "OccurredAt" < @to
                ),
                leaves AS (
                    SELECT "ViewId", "VisitorId", "DwellMs", "MaxScrollPercent"
                    FROM "AnalyticsEvents"
                    WHERE "EventType" = 'page_leave' AND NOT "IsBot"
                      AND "OccurredAt" >= @from AND "OccurredAt" < @to AND "ViewId" IS NOT NULL
                ),
                qualified AS (
                    SELECT v."ViewId", MAX(l."DwellMs") AS dwell_ms
                    FROM views v
                    JOIN leaves l ON l."ViewId" = v."ViewId" AND l."VisitorId" = v."VisitorId"
                    WHERE l."DwellMs" >= @dwell_ms OR l."MaxScrollPercent" >= @scroll_pct
                    GROUP BY v."ViewId"
                )
                SELECT
                    percentile_cont(0.5) WITHIN GROUP (ORDER BY dwell_ms)::double precision AS median_ms,
                    AVG(dwell_ms)::double precision AS average_ms
                FROM qualified
                WHERE dwell_ms IS NOT NULL
                """;

            var rows = await QueryAsync(sql, p =>
            {
                AddRangeParameters(p, fromUtc, toUtc);
                p.Add(Int("dwell_ms", thresholds.ValidReadDwellMs));
                p.Add(Int("scroll_pct", thresholds.ValidReadScrollPercent));
            }, r => new AnalyticsDwellStatsRow(
                r.IsDBNull(0) ? null : r.GetDouble(0),
                r.IsDBNull(1) ? null : r.GetDouble(1)), cancellationToken);
            return rows.Single();
        }

        // ------------------------------------------------------------------ search

        public async Task<AnalyticsSearchStatsRow> GetSearchStatsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default)
        {
            const string sql = """
                WITH submits AS (
                    SELECT "SearchId",
                           MAX("Properties"->>'query') AS query,
                           MAX(CASE WHEN ("Properties"->>'resultCount') ~ '^[0-9]{1,9}$'
                                    THEN ("Properties"->>'resultCount')::int END) AS result_count
                    FROM "AnalyticsEvents"
                    WHERE "EventType" = 'search_submit' AND NOT "IsBot"
                      AND "OccurredAt" >= @from AND "OccurredAt" < @to
                      AND "SearchId" IS NOT NULL
                    GROUP BY "SearchId"
                ),
                clicks AS (
                    SELECT DISTINCT "SearchId"
                    FROM "AnalyticsEvents"
                    WHERE "EventType" = 'search_result_click' AND NOT "IsBot"
                      AND "OccurredAt" >= @from AND "OccurredAt" < @to
                      AND "SearchId" IS NOT NULL
                )
                SELECT
                    COUNT(*)::int AS total_searches,
                    COUNT(*) FILTER (WHERE s.result_count > 0)::int AS with_results,
                    COUNT(*) FILTER (WHERE s.result_count = 0)::int AS zero_results,
                    COUNT(*) FILTER (
                        WHERE s.result_count > 0
                          AND EXISTS (SELECT 1 FROM clicks c WHERE c."SearchId" = s."SearchId")
                    )::int AS with_click
                FROM submits s
                """;

            var rows = await QueryAsync(sql, p => AddRangeParameters(p, fromUtc, toUtc),
                r => new AnalyticsSearchStatsRow(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3)),
                cancellationToken);
            return rows.Single();
        }

        public async Task<IReadOnlyList<AnalyticsTopQueryRow>> GetTopQueriesAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, int limit, CancellationToken cancellationToken = default)
        {
            const string sql = """
                WITH submits AS (
                    SELECT "SearchId",
                           MAX("Properties"->>'query') AS query,
                           MAX(CASE WHEN ("Properties"->>'resultCount') ~ '^[0-9]{1,9}$'
                                    THEN ("Properties"->>'resultCount')::int END) AS result_count
                    FROM "AnalyticsEvents"
                    WHERE "EventType" = 'search_submit' AND NOT "IsBot"
                      AND "OccurredAt" >= @from AND "OccurredAt" < @to
                      AND "SearchId" IS NOT NULL
                    GROUP BY "SearchId"
                )
                SELECT query,
                       COUNT(*)::int AS search_count,
                       COUNT(*) FILTER (WHERE result_count = 0)::int AS zero_result_count
                FROM submits
                WHERE query IS NOT NULL AND query <> ''
                GROUP BY query
                ORDER BY search_count DESC, query ASC
                LIMIT @limit
                """;

            return await QueryAsync(sql, p =>
            {
                AddRangeParameters(p, fromUtc, toUtc);
                p.Add(Int("limit", limit));
            }, r => new AnalyticsTopQueryRow(r.GetString(0), r.GetInt32(1), r.GetInt32(2)), cancellationToken);
        }

        public async Task<IReadOnlyList<AnalyticsQueryCountRow>> GetZeroResultQueriesAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, int limit, CancellationToken cancellationToken = default)
        {
            const string sql = """
                WITH submits AS (
                    SELECT "SearchId",
                           MAX("Properties"->>'query') AS query,
                           MAX(CASE WHEN ("Properties"->>'resultCount') ~ '^[0-9]{1,9}$'
                                    THEN ("Properties"->>'resultCount')::int END) AS result_count
                    FROM "AnalyticsEvents"
                    WHERE "EventType" = 'search_submit' AND NOT "IsBot"
                      AND "OccurredAt" >= @from AND "OccurredAt" < @to
                      AND "SearchId" IS NOT NULL
                    GROUP BY "SearchId"
                )
                SELECT query, COUNT(*)::int AS search_count
                FROM submits
                WHERE query IS NOT NULL AND query <> '' AND result_count = 0
                GROUP BY query
                ORDER BY search_count DESC, query ASC
                LIMIT @limit
                """;

            return await QueryAsync(sql, p =>
            {
                AddRangeParameters(p, fromUtc, toUtc);
                p.Add(Int("limit", limit));
            }, r => new AnalyticsQueryCountRow(r.GetString(0), r.GetInt32(1)), cancellationToken);
        }

        public async Task<IReadOnlyList<AnalyticsRecentSearchRow>> GetRecentSearchesAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, int limit, CancellationToken cancellationToken = default)
        {
            const string sql = """
                SELECT "SearchId",
                       COALESCE("Properties"->>'query', '') AS query,
                       CASE WHEN ("Properties"->>'resultCount') ~ '^[0-9]{1,9}$'
                            THEN ("Properties"->>'resultCount')::int END AS result_count,
                       "OccurredAt",
                       "Path"
                FROM "AnalyticsEvents"
                WHERE "EventType" = 'search_submit' AND NOT "IsBot"
                  AND "OccurredAt" >= @from AND "OccurredAt" < @to
                  AND COALESCE("Properties"->>'query', '') <> ''
                ORDER BY "OccurredAt" DESC, "Id" DESC
                LIMIT @limit
                """;

            return await QueryAsync(sql, p =>
            {
                AddRangeParameters(p, fromUtc, toUtc);
                p.Add(Int("limit", limit));
            }, r => new AnalyticsRecentSearchRow(
                r.IsDBNull(0) ? null : r.GetGuid(0),
                r.GetString(1),
                r.IsDBNull(2) ? null : r.GetInt32(2),
                ReadUtc(r, 3),
                r.IsDBNull(4) ? null : r.GetString(4)), cancellationToken);
        }

        // ------------------------------------------------------------------ visits

        public async Task<(int Total, IReadOnlyList<AnalyticsVisitItemDto> Items)> GetVisitsAsync(
            DateTimeOffset fromUtc, DateTimeOffset toUtc, string? pathPrefix, string? sourceType,
            int page, int pageSize, CancellationToken cancellationToken = default)
        {
            const string filter = """
                WHERE "OccurredAt" >= @from AND "OccurredAt" < @to
                  AND (@path_prefix IS NULL OR starts_with("Path", @path_prefix))
                  AND (@source IS NULL OR "SourceType" = @source)
                """;

            var countSql = "SELECT COUNT(*)::int FROM \"AnalyticsEvents\"\n" + filter;
            var countRows = await QueryAsync(countSql, p =>
            {
                AddRangeParameters(p, fromUtc, toUtc);
                p.Add(NullableText("path_prefix", pathPrefix));
                p.Add(NullableText("source", sourceType));
            }, r => r.GetInt32(0), cancellationToken);
            var total = countRows.Single();

            var itemsSql = $"""
                SELECT "Id", "EventId", "EventType", "OccurredAt", "ClientAt", "ViewId", "VisitorId",
                       "RouteName", "TargetType", "TargetId", "TargetSlug", "Path", "SearchId",
                       "SourceType", "SourceDetail", "ReferrerHost", "ReferrerUrl",
                       "UtmSource", "UtmMedium", "UtmCampaign", "UtmTerm", "UtmContent",
                       "DeviceType", "Browser", "Os", "IsBot", "IpAddress",
                       "Country", "Region", "City", "DwellMs", "MaxScrollPercent", "Properties"
                FROM "AnalyticsEvents"
                {filter}
                ORDER BY "OccurredAt" DESC, "Id" DESC
                LIMIT @limit OFFSET @offset
                """;

            var offset = (page - 1) * pageSize;
            var items = await QueryAsync(itemsSql, p =>
            {
                AddRangeParameters(p, fromUtc, toUtc);
                p.Add(NullableText("path_prefix", pathPrefix));
                p.Add(NullableText("source", sourceType));
                p.Add(Int("limit", pageSize));
                p.Add(Int("offset", offset));
            }, ReadVisit, cancellationToken);

            return (total, items);
        }

        private static AnalyticsVisitItemDto ReadVisit(DbDataReader r)
        {
            JsonElement? properties = null;
            if (!r.IsDBNull(32))
            {
                using var doc = JsonDocument.Parse(r.GetString(32));
                properties = doc.RootElement.Clone();
            }

            return new AnalyticsVisitItemDto(
                r.GetInt64(0),
                r.GetGuid(1),
                r.GetString(2),
                ReadUtc(r, 3),
                ReadNullableUtc(r, 4),
                r.IsDBNull(5) ? null : r.GetGuid(5),
                r.GetGuid(6),
                r.GetString(7),
                r.IsDBNull(8) ? null : r.GetString(8),
                r.IsDBNull(9) ? null : r.GetGuid(9),
                r.IsDBNull(10) ? null : r.GetString(10),
                r.IsDBNull(11) ? null : r.GetString(11),
                r.IsDBNull(12) ? null : r.GetGuid(12),
                r.GetString(13),
                r.IsDBNull(14) ? null : r.GetString(14),
                r.IsDBNull(15) ? null : r.GetString(15),
                r.IsDBNull(16) ? null : r.GetString(16),
                r.IsDBNull(17) ? null : r.GetString(17),
                r.IsDBNull(18) ? null : r.GetString(18),
                r.IsDBNull(19) ? null : r.GetString(19),
                r.IsDBNull(20) ? null : r.GetString(20),
                r.IsDBNull(21) ? null : r.GetString(21),
                r.GetString(22),
                r.GetString(23),
                r.GetString(24),
                r.GetBoolean(25),
                r.IsDBNull(26) ? null : r.GetString(26),
                r.IsDBNull(27) ? null : r.GetString(27),
                r.IsDBNull(28) ? null : r.GetString(28),
                r.IsDBNull(29) ? null : r.GetString(29),
                r.IsDBNull(30) ? null : r.GetInt32(30),
                r.IsDBNull(31) ? null : r.GetInt16(31),
                properties);
        }

        // ------------------------------------------------------------------ SQL helpers

        private async Task<List<T>> QueryAsync<T>(
            string sql,
            Action<NpgsqlParameterCollection> bind,
            Func<DbDataReader, T> map,
            CancellationToken cancellationToken)
        {
            var connection = (NpgsqlConnection)_context.Database.GetDbConnection();
            var shouldClose = connection.State != ConnectionState.Open;
            if (shouldClose) await connection.OpenAsync(cancellationToken);
            try
            {
                await using var command = new NpgsqlCommand(sql, connection);
                bind(command.Parameters);
                await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
                var rows = new List<T>();
                while (await reader.ReadAsync(cancellationToken))
                    rows.Add(map(reader));
                return rows;
            }
            finally
            {
                if (shouldClose) await connection.CloseAsync();
            }
        }

        private static void AddRangeParameters(NpgsqlParameterCollection p, DateTimeOffset fromUtc, DateTimeOffset toUtc)
        {
            p.Add(Tz("from", fromUtc));
            p.Add(Tz("to", toUtc));
        }

        private static NpgsqlParameter Tz(string name, DateTimeOffset value) =>
            new(name, NpgsqlDbType.TimestampTz) { Value = value.UtcDateTime };

        private static NpgsqlParameter Int(string name, int value) =>
            new(name, NpgsqlDbType.Integer) { Value = value };

        private static NpgsqlParameter Text(string name, string value) =>
            new(name, NpgsqlDbType.Text) { Value = value };

        private static NpgsqlParameter NullableText(string name, string? value) =>
            new(name, NpgsqlDbType.Varchar) { Value = (object?)value ?? DBNull.Value };

        private static DateTimeOffset ReadUtc(DbDataReader reader, int ordinal)
        {
            var value = reader.GetDateTime(ordinal);
            return new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc));
        }

        private static DateTimeOffset? ReadNullableUtc(DbDataReader reader, int ordinal) =>
            reader.IsDBNull(ordinal) ? null : ReadUtc(reader, ordinal);
    }
}
