using System.Security.Cryptography;
using System.Text;
using Blog.Application.Interfaces;
using Blog.Application.Services.Analytics;

namespace Blog.Tests.Unit;

public sealed class VisitorIdGeneratorTests
{
    private const string Secret = "unit-test-secret-0123456789abcdefghijklmnopqrstuvwxyz";

    private static VisitorIdGenerator Create(string timezone = "Asia/Shanghai") => new(new AnalyticsOptions
    {
        VisitorHashSecret = Secret,
        Timezone = timezone,
    });

    [Fact]
    public void 同一IP_UA_自然日内派生结果稳定()
    {
        var generator = Create();
        var now = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

        var first = generator.CreateFallback("203.0.113.10", "UA/1.0", now);
        var second = generator.CreateFallback("203.0.113.10", "UA/1.0", now.AddHours(5));

        Assert.Equal(first, second);
        Assert.NotEqual(Guid.Empty, first);
    }

    [Fact]
    public void IP_UA_日期任一变化则派生结果变化()
    {
        var generator = Create();
        var now = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);
        var baseline = generator.CreateFallback("203.0.113.10", "UA/1.0", now);

        Assert.NotEqual(baseline, generator.CreateFallback("203.0.113.11", "UA/1.0", now));
        Assert.NotEqual(baseline, generator.CreateFallback("203.0.113.10", "UA/2.0", now));
        Assert.NotEqual(baseline, generator.CreateFallback("203.0.113.10", "UA/1.0", now.AddDays(1)));
    }

    [Fact]
    public void 与HMAC_SHA256独立计算结果一致()
    {
        var generator = Create();
        // 2026-12-27 23:30 Asia/Shanghai = 15:30 UTC
        var now = new DateTimeOffset(2026, 12, 27, 15, 30, 0, TimeSpan.Zero);

        var actual = generator.CreateFallback("203.0.113.10", "Mozilla/5.0 Test", now);

        var payload = "203.0.113.10\nMozilla/5.0 Test\n2026-12-27";
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.UTF8.GetBytes(payload));
        var expected = new Guid(hash.AsSpan(0, 16));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void 按站点时区的自然日轮换_UTC跨日但本地未跨日时不变()
    {
        var generator = Create("Asia/Shanghai");
        // 上海 2026-12-27 23:59:59 / 2026-12-28 00:00:00 = UTC 15:59:59 / 16:00:00
        var beforeMidnight = new DateTimeOffset(2026, 12, 27, 15, 59, 59, TimeSpan.Zero);
        var afterMidnight = new DateTimeOffset(2026, 12, 27, 16, 0, 0, TimeSpan.Zero);

        Assert.NotEqual(
            generator.CreateFallback("203.0.113.10", "UA", beforeMidnight),
            generator.CreateFallback("203.0.113.10", "UA", afterMidnight));

        // 同一 UTC 日的两个时刻（上海已是两天）：23:30 与 23:59:59 都属 12-27
        Assert.Equal(
            generator.CreateFallback("203.0.113.10", "UA", new DateTimeOffset(2026, 12, 27, 15, 30, 0, TimeSpan.Zero)),
            generator.CreateFallback("203.0.113.10", "UA", beforeMidnight));
    }

    [Fact]
    public void 缺省IP与UA也能稳定派生()
    {
        var generator = Create();
        var now = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

        var first = generator.CreateFallback(null, null, now);
        var second = generator.CreateFallback(null, null, now);

        Assert.Equal(first, second);
        Assert.NotEqual(Guid.Empty, first);
        // IP 为 null 与空串归一为同一 "unknown"
        Assert.Equal(first, generator.CreateFallback("  ", "", now));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("not-a-uuid", false)]
    [InlineData("00000000-0000-0000-0000-000000000000", false)]
    public void 非法Cookie值不采用(string? cookie, bool expected)
    {
        Assert.Equal(expected, VisitorIdGenerator.TryReadCookie(cookie, out _));
    }

    [Fact]
    public void 合法Cookie值被采用()
    {
        var id = Guid.NewGuid();
        Assert.True(VisitorIdGenerator.TryReadCookie(id.ToString("D"), out var parsed));
        Assert.Equal(id, parsed);
    }
}
