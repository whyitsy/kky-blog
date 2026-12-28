using System.Globalization;
using Blog.Application.Common;
using Blog.Application.Common.Exceptions;
using Blog.Application.Interfaces;

namespace Blog.Application.Services.Analytics
{
    /// <summary>
    /// 查询日期区间：<c>from</c>/<c>to</c> 是**站点时区**的自然日（含首尾），
    /// 转成 UTC 边界 [FromUtc, ToUtc) 交给 SQL；对比期为紧邻的等长上一周期。
    /// </summary>
    public sealed class AnalyticsDateRange
    {
        public const string DateFormat = "yyyy-MM-dd";

        private readonly TimeZoneInfo _timeZone;

        private AnalyticsDateRange(
            DateOnly from,
            DateOnly to,
            DateOnly previousFrom,
            DateOnly previousTo,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            DateTimeOffset previousFromUtc,
            DateTimeOffset previousToUtc,
            TimeZoneInfo timeZone,
            string timezone)
        {
            From = from;
            To = to;
            PreviousFrom = previousFrom;
            PreviousTo = previousTo;
            FromUtc = fromUtc;
            ToUtc = toUtc;
            PreviousFromUtc = previousFromUtc;
            PreviousToUtc = previousToUtc;
            _timeZone = timeZone;
            Timezone = timezone;
        }

        public DateOnly From { get; }
        public DateOnly To { get; }
        public DateOnly PreviousFrom { get; }
        public DateOnly PreviousTo { get; }
        public DateTimeOffset FromUtc { get; }
        public DateTimeOffset ToUtc { get; }
        public DateTimeOffset PreviousFromUtc { get; }
        public DateTimeOffset PreviousToUtc { get; }
        public string Timezone { get; }
        public int Days => To.DayNumber - From.DayNumber + 1;

        public AnalyticsRangeDto ToDto() => new(Format(From), Format(To), Timezone);

        public AnalyticsRangeDto ToPreviousDto() => new(Format(PreviousFrom), Format(PreviousTo), Timezone);

        /// <summary>某个 UTC 时间点在站点时区的自然日</summary>
        public DateOnly ToLocalDate(DateTimeOffset utc) =>
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, _timeZone).DateTime);

        /// <summary>站点时区的某个自然日 00:00 对应的 UTC 时刻</summary>
        public DateTimeOffset LocalDateToUtc(DateOnly date)
        {
            var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            var utc = TimeZoneInfo.ConvertTimeToUtc(local, _timeZone);
            return new DateTimeOffset(utc, TimeSpan.Zero);
        }

        public static string Format(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

        /// <summary>
        /// 解析并校验 from/to。省略 to 默认站点时区今天，省略 from 默认 to 往前 29 天；
        /// 非法格式、from &gt; to、超过 <see cref="AnalyticsOptions.MaxRangeDays"/> 均抛 4001。
        /// </summary>
        public static AnalyticsDateRange Parse(
            string? from, string? to, AnalyticsOptions options, DateTimeOffset nowUtc)
        {
            var timezone = options.Timezone;
            TimeZoneInfo timeZone;
            try
            {
                timeZone = TimeZoneInfo.FindSystemTimeZoneById(timezone);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                throw new InvalidOperationException($"Analytics:Timezone 配置的时区无效：{timezone}", ex);
            }

            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, timeZone).DateTime);

            var toDate = to is null ? today : ParseDate(to, "to");
            var fromDate = from is null
                ? toDate.AddDays(-(options.DefaultRangeDays - 1))
                : ParseDate(from, "from");

            if (fromDate > toDate)
                throw new BusinessException("开始日期不能晚于结束日期", ErrorCodes.InvalidArgument);

            var days = toDate.DayNumber - fromDate.DayNumber + 1;
            if (days > options.MaxRangeDays)
                throw new BusinessException($"日期范围不能超过 {options.MaxRangeDays} 天", ErrorCodes.InvalidArgument);

            var previousTo = fromDate.AddDays(-1);
            var previousFrom = fromDate.AddDays(-days);

            return new AnalyticsDateRange(
                fromDate,
                toDate,
                previousFrom,
                previousTo,
                ToUtcBoundary(fromDate, timeZone),
                ToUtcBoundary(toDate.AddDays(1), timeZone),
                ToUtcBoundary(previousFrom, timeZone),
                ToUtcBoundary(previousTo.AddDays(1), timeZone),
                timeZone,
                timezone);
        }

        private static DateOnly ParseDate(string raw, string field)
        {
            if (!DateOnly.TryParseExact(raw.Trim(), DateFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date))
            {
                throw new BusinessException($"参数「{field}」日期格式应为 yyyy-MM-dd", ErrorCodes.InvalidArgument);
            }
            return date;
        }

        private static DateTimeOffset ToUtcBoundary(DateOnly date, TimeZoneInfo timeZone)
        {
            var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            var utc = TimeZoneInfo.ConvertTimeToUtc(local, timeZone);
            return new DateTimeOffset(utc, TimeSpan.Zero);
        }
    }
}
