using Blog.Application.Common;
using Blog.Application.Common.Exceptions;
using Blog.Application.Interfaces;
using Blog.Application.Services.Analytics;

namespace Blog.Tests.Unit;

public sealed class AnalyticsDateRangeTests
{
    private static readonly AnalyticsOptions Options = CreateOptions();

    private static AnalyticsOptions CreateOptions()
    {
        var options = new AnalyticsOptions();
        options.Normalize();
        return options;
    }

    [Fact]
    public void 上海时区自然日转UTC边界()
    {
        var range = AnalyticsDateRange.Parse("2025-06-01", "2025-06-02", Options,
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

        Assert.Equal("2025-06-01", range.From.ToString("yyyy-MM-dd"));
        Assert.Equal("2025-06-02", range.To.ToString("yyyy-MM-dd"));
        Assert.Equal(new DateTimeOffset(2025, 5, 31, 16, 0, 0, TimeSpan.Zero), range.FromUtc);
        Assert.Equal(new DateTimeOffset(2025, 6, 2, 16, 0, 0, TimeSpan.Zero), range.ToUtc);
        Assert.Equal(2, range.Days);
        Assert.Equal("Asia/Shanghai", range.Timezone);
    }

    [Fact]
    public void 对比期为紧邻的等长上一周期()
    {
        var range = AnalyticsDateRange.Parse("2025-06-01", "2025-06-02", Options,
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

        Assert.Equal("2025-05-30", AnalyticsDateRange.Format(range.PreviousFrom));
        Assert.Equal("2025-05-31", AnalyticsDateRange.Format(range.PreviousTo));
        Assert.Equal(new DateTimeOffset(2025, 5, 29, 16, 0, 0, TimeSpan.Zero), range.PreviousFromUtc);
        Assert.Equal(new DateTimeOffset(2025, 5, 31, 16, 0, 0, TimeSpan.Zero), range.PreviousToUtc);
    }

    [Fact]
    public void 省略from_to默认站点时区今天与最近30天()
    {
        // UTC 2026-12-27 15:30 = 上海 2026-12-27 23:30
        var now = new DateTimeOffset(2026, 12, 27, 15, 30, 0, TimeSpan.Zero);
        var range = AnalyticsDateRange.Parse(null, null, Options, now);

        Assert.Equal("2026-12-27", AnalyticsDateRange.Format(range.To));
        Assert.Equal("2026-11-28", AnalyticsDateRange.Format(range.From));
        Assert.Equal(30, range.Days);
    }

    [Fact]
    public void 只给from时to默认今天_只给to时from往前29天()
    {
        var now = new DateTimeOffset(2026, 12, 27, 15, 30, 0, TimeSpan.Zero);
        var onlyFrom = AnalyticsDateRange.Parse("2026-12-01", null, Options, now);
        Assert.Equal("2026-12-27", AnalyticsDateRange.Format(onlyFrom.To));
        Assert.Equal(27, onlyFrom.Days);

        var onlyTo = AnalyticsDateRange.Parse(null, "2026-12-10", Options, now);
        Assert.Equal("2026-11-11", AnalyticsDateRange.Format(onlyTo.From));
        Assert.Equal(30, onlyTo.Days);
    }

    [Fact]
    public void 本地日期换算按站点时区()
    {
        var range = AnalyticsDateRange.Parse("2025-06-01", "2025-06-02", Options,
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var localDate = range.ToLocalDate(new DateTimeOffset(2025, 5, 31, 15, 59, 59, TimeSpan.Zero));
        Assert.Equal("2025-05-31", AnalyticsDateRange.Format(localDate));
        Assert.Equal("2025-06-01", AnalyticsDateRange.Format(
            range.ToLocalDate(new DateTimeOffset(2025, 5, 31, 16, 0, 0, TimeSpan.Zero))));
    }

    [Theory]
    [InlineData("2025-06-02", "2025-06-01")] // from > to
    [InlineData("2025/06/01", "2025-06-02")] // 格式错误
    [InlineData("2025-06-01", "not-a-date")]
    [InlineData("2024-01-01", "2025-06-01")] // 517 天 > 365
    public void 非法区间抛出4001(string from, string to)
    {
        var ex = Assert.Throws<BusinessException>(() =>
            AnalyticsDateRange.Parse(from, to, Options, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal(ErrorCodes.InvalidArgument, ex.Code);
        Assert.Contains("日期", ex.Message);
    }

    [Fact]
    public void 恰好365天允许_366天拒绝()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var allowed = AnalyticsDateRange.Parse("2025-01-01", "2025-12-31", Options, now);
        Assert.Equal(365, allowed.Days);

        var ex = Assert.Throws<BusinessException>(() =>
            AnalyticsDateRange.Parse("2025-01-01", "2026-01-01", Options, now));
        Assert.Equal(ErrorCodes.InvalidArgument, ex.Code);
    }

    [Fact]
    public void 非法时区在配置规范化时直接失败()
    {
        var options = new AnalyticsOptions { Timezone = "Not/AZone" };
        Assert.Throws<InvalidOperationException>(() => options.Normalize());
    }
}
