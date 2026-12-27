using System.Net;
using Blog.Application.Common;
using Blog.Application.Interfaces;
using Blog.Application.Services.Analytics;
using Blog.Domain.Entities;
using Blog.Infrastructure.Analytics;
using Blog.Infrastructure.Persistence;
using Blog.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.Tests.Integration;

/// <summary>
/// A06/B12 的 ViewCount 物化测试：
///   - 只把“非机器人 + page_view + target_type=post + target_id 非空”的事件计入 Posts.ViewCount；
///   - 一事件只计一次（ViewCountApplied 游标），重复运行不重复累加；
///   - 计完后清掉文章/站点统计缓存，公开详情接口能立即读到新值；
///   - 不修改其它事件类型的标记（它们不参与物化）。
/// 测试夹具已关闭后台任务，这里手动调用 PostViewCountMaterializer，避免与用例并发。
/// </summary>
[Collection(BlogApiCollection.Name)]
public sealed class ViewCountMaterializerTests
{
    private readonly BlogApiFixture _fixture;

    public ViewCountMaterializerTests(BlogApiFixture fixture)
    {
        _fixture = fixture;
    }

    private static async Task<int> RunOnceAsync(BlogApiFixture fixture)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        return await scope.ServiceProvider
            .GetRequiredService<PostViewCountMaterializer>()
            .RunOnceAsync();
    }

    private static Task<int> ReadViewCountAsync(BlogApiFixture fixture, Guid postId) =>
        AnalyticsTestSupport.WithDbAsync(fixture, async db =>
            await db.Posts.AsNoTracking().Where(p => p.Id == postId).Select(p => p.ViewCount).SingleAsync());

    [Fact]
    public async Task 物化_只计入非机器人文章打开事件_且重复运行不重复累加()
    {
        var postA = await AnalyticsTestSupport.SeedPostAsync(_fixture, $"物化A-{Guid.NewGuid():N}");
        var postB = await AnalyticsTestSupport.SeedPostAsync(_fixture, $"物化B-{Guid.NewGuid():N}");
        var when = AnalyticsTestSupport.Local(2026, 1, 5, 10);

        // A：2 个有效文章打开（非机器人）
        var a1 = AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView, when,
            targetType: "post", targetId: postA, targetSlug: "a", path: "/post/a");
        var a2 = AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView, when,
            targetType: "post", targetId: postA, targetSlug: "a", path: "/post/a");
        // A：机器人打开不计
        var bot = AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView, when,
            targetType: "post", targetId: postA, targetSlug: "a", path: "/post/a", isBot: true);
        // A：离开事件、非文章页面事件、缺少 target_id 的文章事件都不计
        var leave = AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageLeave, when,
            targetType: "post", targetId: postA, targetSlug: "a", path: "/post/a");
        var home = AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView, when,
            targetType: "home", path: "/");
        var noTarget = AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView, when,
            targetType: "post", path: "/post/missing");
        // B：1 个有效文章打开
        var b1 = AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView, when,
            targetType: "post", targetId: postB, targetSlug: "b", path: "/post/b");

        var all = new[] { a1, a2, bot, leave, home, noTarget, b1 };
        await AnalyticsTestSupport.SeedAsync(_fixture, all);

        var processed = await RunOnceAsync(_fixture);
        Assert.Equal(3, processed);
        Assert.Equal(2, await ReadViewCountAsync(_fixture, postA));
        Assert.Equal(1, await ReadViewCountAsync(_fixture, postB));

        var refreshed = (await AnalyticsTestSupport.FindEventsAsync(
                _fixture, all.Select(e => e.EventId).ToArray()))
            .ToDictionary(e => e.EventId);
        Assert.True(refreshed[a1.EventId].ViewCountApplied);
        Assert.True(refreshed[a2.EventId].ViewCountApplied);
        Assert.True(refreshed[b1.EventId].ViewCountApplied);
        // 不参与物化的事件保持未标记（它们未来也不会被任务选中）
        Assert.False(refreshed[bot.EventId].ViewCountApplied);
        Assert.False(refreshed[leave.EventId].ViewCountApplied);
        Assert.False(refreshed[home.EventId].ViewCountApplied);
        Assert.False(refreshed[noTarget.EventId].ViewCountApplied);

        // 第二次运行没有未处理事件：返回 0，计数不变
        Assert.Equal(0, await RunOnceAsync(_fixture));
        Assert.Equal(2, await ReadViewCountAsync(_fixture, postA));
        Assert.Equal(1, await ReadViewCountAsync(_fixture, postB));
    }

    [Fact]
    public async Task 物化_清除文章详情缓存_公开接口立即读到新计数()
    {
        var postId = await AnalyticsTestSupport.SeedPostAsync(_fixture, $"物化缓存-{Guid.NewGuid():N}");
        var slug = SlugRules.Fallback(SlugRules.PostFallbackPrefix, postId);
        var api = new ApiClient(_fixture.CreateClient());

        // 先读一次：此时 ViewCount=0，详情被写入缓存
        var (beforeStatus, beforeCode, before, beforeMessage) = await api.CallAsync<SeoPostDetail>(
            HttpMethod.Get, $"/api/posts/by-slug/{slug}");
        Assert.True(beforeStatus == HttpStatusCode.OK && beforeCode == Codes.Ok && before is not null,
            $"读取详情失败 status={beforeStatus} code={beforeCode} {beforeMessage}");
        Assert.Equal(0, before!.ViewCount);

        var open = AnalyticsTestSupport.MakeEvent(AnalyticsEventTypes.PageView,
            AnalyticsTestSupport.Local(2026, 1, 6, 9),
            targetType: "post", targetId: postId, targetSlug: slug, path: $"/post/{slug}");
        await AnalyticsTestSupport.SeedAsync(_fixture, open);

        Assert.Equal(1, await RunOnceAsync(_fixture));

        // 物化提交后必须清缓存，否则这里会读到缓存的旧 ViewCount=0
        var (afterStatus, afterCode, after, afterMessage) = await api.CallAsync<SeoPostDetail>(
            HttpMethod.Get, $"/api/posts/by-slug/{slug}");
        Assert.True(afterStatus == HttpStatusCode.OK && afterCode == Codes.Ok && after is not null,
            $"读取详情失败 status={afterStatus} code={afterCode} {afterMessage}");
        Assert.Equal(1, after!.ViewCount);
        Assert.Equal(1, await ReadViewCountAsync(_fixture, postId));

        // 事件只计一次：再次物化不会继续累加
        Assert.Equal(0, await RunOnceAsync(_fixture));
        var (reStatus, _, re, _) = await api.CallAsync<SeoPostDetail>(
            HttpMethod.Get, $"/api/posts/by-slug/{slug}");
        Assert.Equal(HttpStatusCode.OK, reStatus);
        Assert.Equal(1, re!.ViewCount);
    }
}
