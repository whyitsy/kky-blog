using Blog.Application.Services.Analytics;
using Blog.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.Tests.Integration;

/// <summary>
/// 保留清理端到端测试：超过 730 天的事件连同原始 IP 一起删除；未过期事件与 IP 保留。
/// （不验证后台 HostedService 的定时器等待，只验证清理服务本身在真实 PostgreSQL 上的行为。）
/// </summary>
[Collection(BlogApiCollection.Name)]
public sealed class AnalyticsRetentionTests
{
    private readonly BlogApiFixture _fixture;

    public AnalyticsRetentionTests(BlogApiFixture fixture)
    {
        _fixture = fixture;
        _ = fixture.CreateClient(); // 触发宿主启动
    }

    [Fact]
    public async Task 超过730天的事件连同原始IP被删除_近期事件与IP保留_重复执行幂等()
    {
        var now = DateTimeOffset.UtcNow;
        var oldEvent = AnalyticsTestSupport.MakeEvent(
            AnalyticsEventTypes.PageView, now.AddDays(-731), viewId: Guid.NewGuid(),
            targetType: "home", path: "/", ipAddress: "203.0.113.250");
        var recentEvent = AnalyticsTestSupport.MakeEvent(
            AnalyticsEventTypes.PageView, now.AddDays(-100), viewId: Guid.NewGuid(),
            targetType: "home", path: "/", ipAddress: "203.0.113.251");
        await AnalyticsTestSupport.SeedAsync(_fixture, oldEvent, recentEvent);

        int deleted;
        DateTimeOffset cutoff;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var retention = scope.ServiceProvider.GetRequiredService<AnalyticsRetentionService>();
            var result = await retention.RunOnceAsync();
            deleted = result.Deleted;
            cutoff = result.Cutoff;
        }

        Assert.True(deleted >= 1, $"应删除超过 730 天的旧事件，实际删除 {deleted}");
        Assert.InRange(cutoff, DateTimeOffset.UtcNow.AddDays(-730.1), DateTimeOffset.UtcNow.AddDays(-729.9));

        // 旧事件整行删除（原始 IP 随之删除，不存在“事件还在但 IP 清空”的 30 天路径）
        Assert.Null(await AnalyticsTestSupport.FindEventAsync(_fixture, oldEvent.EventId));

        // 近期事件保留，原始 IP 仍在
        var recent = await AnalyticsTestSupport.FindEventAsync(_fixture, recentEvent.EventId);
        Assert.NotNull(recent);
        Assert.Equal("203.0.113.251", recent!.IpAddress);

        // 幂等：再次执行为 0 删除
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var retention = scope.ServiceProvider.GetRequiredService<AnalyticsRetentionService>();
            var second = await retention.RunOnceAsync();
            Assert.Equal(0, second.Deleted);
        }
    }
}
