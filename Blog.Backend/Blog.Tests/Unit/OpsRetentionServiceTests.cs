using Blog.Application.Interfaces;
using Blog.Application.Services.Ops;
using Moq;

namespace Blog.Tests.Unit;

/// <summary>
/// Phase 3 运维/安全数据保留清理：请求指标 180 天、安全事件 180 天、
/// SSR 路由事件 90 天、操作审计 180 天；各表 cutoff 独立计算并可重入。
/// </summary>
public sealed class OpsRetentionServiceTests
{
    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;
        public FixedTimeProvider(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    [Fact]
    public async Task 默认保留期_按TimeProvider计算四类cutoff并汇总删除计数()
    {
        var now = new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var options = new AnalyticsOptions();
        options.Normalize();
        var expectedRequest = now.AddDays(-180);
        var expectedSecurity = now.AddDays(-180);
        var expectedSeo = now.AddDays(-90);
        var expectedAudit = now.AddDays(-180);

        var store = new Mock<IOpsRetentionStore>();
        store.Setup(s => s.DeleteRequestMetricsOlderThanAsync(expectedRequest, It.IsAny<CancellationToken>()))
            .ReturnsAsync(11);
        store.Setup(s => s.DeleteSecurityEventsOlderThanAsync(expectedSecurity, It.IsAny<CancellationToken>()))
            .ReturnsAsync(7);
        store.Setup(s => s.DeleteSeoRouteEventsOlderThanAsync(expectedSeo, It.IsAny<CancellationToken>()))
            .ReturnsAsync(3);
        store.Setup(s => s.DeleteAuditLogsOlderThanAsync(expectedAudit, It.IsAny<CancellationToken>()))
            .ReturnsAsync(5);

        var service = new OpsRetentionService(store.Object, options, new FixedTimeProvider(now));

        var result = await service.RunOnceAsync();

        Assert.Equal(11, result.RequestMetricsDeleted);
        Assert.Equal(7, result.SecurityEventsDeleted);
        Assert.Equal(3, result.SeoRouteEventsDeleted);
        Assert.Equal(5, result.AuditLogsDeleted);
        Assert.Equal(expectedRequest, result.RequestMetricsCutoff);
        Assert.Equal(expectedSecurity, result.SecurityEventsCutoff);
        Assert.Equal(expectedSeo, result.SeoRouteEventsCutoff);
        Assert.Equal(expectedAudit, result.AuditLogsCutoff);
        store.Verify(s => s.DeleteRequestMetricsOlderThanAsync(expectedRequest, It.IsAny<CancellationToken>()), Times.Once);
        store.Verify(s => s.DeleteSecurityEventsOlderThanAsync(expectedSecurity, It.IsAny<CancellationToken>()), Times.Once);
        store.Verify(s => s.DeleteSeoRouteEventsOlderThanAsync(expectedSeo, It.IsAny<CancellationToken>()), Times.Once);
        store.Verify(s => s.DeleteAuditLogsOlderThanAsync(expectedAudit, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task 自定义保留期_各自使用独立cutoff_并传递取消令牌()
    {
        var now = new DateTimeOffset(2030, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var options = new AnalyticsOptions
        {
            RequestMetricsRetentionDays = 30,
            SecurityEventsRetentionDays = 45,
            SeoRouteEventsRetentionDays = 60,
            AuditLogRetentionDays = 75,
        };
        var requestCutoff = now.AddDays(-30);
        var securityCutoff = now.AddDays(-45);
        var seoCutoff = now.AddDays(-60);
        var auditCutoff = now.AddDays(-75);
        using var cts = new CancellationTokenSource();
        var token = cts.Token;

        var store = new Mock<IOpsRetentionStore>();
        store.Setup(s => s.DeleteRequestMetricsOlderThanAsync(requestCutoff, token)).ReturnsAsync(1);
        store.Setup(s => s.DeleteSecurityEventsOlderThanAsync(securityCutoff, token)).ReturnsAsync(2);
        store.Setup(s => s.DeleteSeoRouteEventsOlderThanAsync(seoCutoff, token)).ReturnsAsync(3);
        store.Setup(s => s.DeleteAuditLogsOlderThanAsync(auditCutoff, token)).ReturnsAsync(4);

        var service = new OpsRetentionService(store.Object, options, new FixedTimeProvider(now));

        var result = await service.RunOnceAsync(token);

        Assert.Equal(1, result.RequestMetricsDeleted);
        Assert.Equal(2, result.SecurityEventsDeleted);
        Assert.Equal(3, result.SeoRouteEventsDeleted);
        Assert.Equal(4, result.AuditLogsDeleted);
        Assert.Equal(requestCutoff, result.RequestMetricsCutoff);
        Assert.Equal(securityCutoff, result.SecurityEventsCutoff);
        Assert.Equal(seoCutoff, result.SeoRouteEventsCutoff);
        Assert.Equal(auditCutoff, result.AuditLogsCutoff);
        store.Verify(s => s.DeleteRequestMetricsOlderThanAsync(requestCutoff, token), Times.Once);
        store.Verify(s => s.DeleteSecurityEventsOlderThanAsync(securityCutoff, token), Times.Once);
        store.Verify(s => s.DeleteSeoRouteEventsOlderThanAsync(seoCutoff, token), Times.Once);
        store.Verify(s => s.DeleteAuditLogsOlderThanAsync(auditCutoff, token), Times.Once);
    }

    [Fact]
    public async Task 清理可重入_重复调用以同一cutoff幂等执行()
    {
        var now = new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var options = new AnalyticsOptions();
        options.Normalize();
        var store = new Mock<IOpsRetentionStore>();
        store.Setup(s => s.DeleteRequestMetricsOlderThanAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
        store.Setup(s => s.DeleteSecurityEventsOlderThanAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
        store.Setup(s => s.DeleteSeoRouteEventsOlderThanAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
        store.Setup(s => s.DeleteAuditLogsOlderThanAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        var service = new OpsRetentionService(store.Object, options, new FixedTimeProvider(now));

        var first = await service.RunOnceAsync();
        var second = await service.RunOnceAsync();

        Assert.Equal(0, first.RequestMetricsDeleted + first.SecurityEventsDeleted
            + first.SeoRouteEventsDeleted + first.AuditLogsDeleted);
        Assert.Equal(first.RequestMetricsCutoff, second.RequestMetricsCutoff);
        Assert.Equal(first.SecurityEventsCutoff, second.SecurityEventsCutoff);
        Assert.Equal(first.SeoRouteEventsCutoff, second.SeoRouteEventsCutoff);
        Assert.Equal(first.AuditLogsCutoff, second.AuditLogsCutoff);
        store.Verify(s => s.DeleteRequestMetricsOlderThanAsync(now.AddDays(-180), It.IsAny<CancellationToken>()), Times.Exactly(2));
        store.Verify(s => s.DeleteSecurityEventsOlderThanAsync(now.AddDays(-180), It.IsAny<CancellationToken>()), Times.Exactly(2));
        store.Verify(s => s.DeleteSeoRouteEventsOlderThanAsync(now.AddDays(-90), It.IsAny<CancellationToken>()), Times.Exactly(2));
        store.Verify(s => s.DeleteAuditLogsOlderThanAsync(now.AddDays(-180), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public void 默认保留期配置为180_180_90_180_且非正数回退默认()
    {
        var options = new AnalyticsOptions();
        options.Normalize();
        Assert.Equal(180, options.RequestMetricsRetentionDays);
        Assert.Equal(180, options.SecurityEventsRetentionDays);
        Assert.Equal(90, options.SeoRouteEventsRetentionDays);
        Assert.Equal(180, options.AuditLogRetentionDays);

        var invalid = new AnalyticsOptions
        {
            RequestMetricsRetentionDays = 0,
            SecurityEventsRetentionDays = -1,
            SeoRouteEventsRetentionDays = 0,
            AuditLogRetentionDays = -5,
        };
        invalid.Normalize();
        Assert.Equal(180, invalid.RequestMetricsRetentionDays);
        Assert.Equal(180, invalid.SecurityEventsRetentionDays);
        Assert.Equal(90, invalid.SeoRouteEventsRetentionDays);
        Assert.Equal(180, invalid.AuditLogRetentionDays);
    }
}

