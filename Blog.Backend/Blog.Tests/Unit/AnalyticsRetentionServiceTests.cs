using Blog.Application.Interfaces;
using Blog.Application.Services.Analytics;
using Blog.Domain.IRepository;
using Moq;

namespace Blog.Tests.Unit;

public sealed class AnalyticsRetentionServiceTests
{
    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;
        public FixedTimeProvider(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private static AnalyticsOptions Options(int batchSize = 2) => new()
    {
        RetentionDays = 730,
        RetentionBatchSize = batchSize,
    };

    [Fact]
    public async Task 按TimeProvider计算730天cutoff并分批删除直到不足一批()
    {
        var now = new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var expectedCutoff = now.AddDays(-730);
        var repository = new Mock<IAnalyticsEventRepository>();
        repository
            .SetupSequence(r => r.DeleteOlderThanAsync(expectedCutoff, 2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(2)
            .ReturnsAsync(2)
            .ReturnsAsync(1);

        var service = new AnalyticsRetentionService(
            repository.Object, Options(), new FixedTimeProvider(now));

        var result = await service.RunOnceAsync();

        Assert.Equal(expectedCutoff, result.Cutoff);
        Assert.Equal(5, result.Deleted);
        repository.Verify(
            r => r.DeleteOlderThanAsync(expectedCutoff, 2, It.IsAny<CancellationToken>()),
            Times.Exactly(3));
    }

    [Fact]
    public async Task 没有过期事件时只调用一次且删除数为0()
    {
        var now = new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var expectedCutoff = now.AddDays(-730);
        var repository = new Mock<IAnalyticsEventRepository>();
        repository
            .Setup(r => r.DeleteOlderThanAsync(expectedCutoff, 5000, It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        var service = new AnalyticsRetentionService(
            repository.Object, Options(batchSize: 5000), new FixedTimeProvider(now));

        var result = await service.RunOnceAsync();

        Assert.Equal(0, result.Deleted);
        repository.Verify(
            r => r.DeleteOlderThanAsync(expectedCutoff, 5000, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task 清理可重入_重复调用以同一cutoff幂等执行()
    {
        var now = new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var expectedCutoff = now.AddDays(-730);
        var repository = new Mock<IAnalyticsEventRepository>();
        repository
            .Setup(r => r.DeleteOlderThanAsync(expectedCutoff, 100, It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        var service = new AnalyticsRetentionService(
            repository.Object, Options(batchSize: 100), new FixedTimeProvider(now));

        await service.RunOnceAsync();
        await service.RunOnceAsync();

        repository.Verify(
            r => r.DeleteOlderThanAsync(expectedCutoff, 100, It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    [Fact]
    public void 默认保留期为730天且原始IP不设30天清零字段()
    {
        var options = new AnalyticsOptions();
        options.Normalize();
        Assert.Equal(730, options.RetentionDays);

        // 事件实体没有独立于事件生命周期的 IP 过期/哈希字段（原始 IP 与事件同周期）
        var properties = typeof(Blog.Domain.Entities.AnalyticsEvent).GetProperties().Select(p => p.Name).ToArray();
        Assert.Contains("IpAddress", properties);
        Assert.DoesNotContain("IpHash", properties);
        Assert.DoesNotContain("UserId", properties);
        Assert.DoesNotContain("SessionId", properties);
    }
}
