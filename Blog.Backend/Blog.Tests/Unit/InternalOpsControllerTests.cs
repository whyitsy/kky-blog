using Blog.Application.Common;
using Blog.Application.Common.Exceptions;
using Blog.Application.Interfaces;
using Blog.WebApi.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Moq;

namespace Blog.Tests.Unit;

/// <summary>
/// SSR → WebApi 内部上报接口（请求指标 / SEO 路由事件）的纯单元测试：
/// 令牌校验、批量上限、路由/方法/状态/计数规范化与 301/404/410 过滤。
/// </summary>
public sealed class InternalOpsControllerTests
{
    private const string Token = "ssr-internal-test-token-0123456789abcdef";

    private static InternalOpsController CreateController(
        Mock<IRequestMetricsRecorder> requestMetrics,
        Mock<ISeoRouteEventRecorder> seoRouteEvents,
        string? providedToken = Token,
        string? configuredToken = Token)
    {
        var controller = new InternalOpsController(
            requestMetrics.Object,
            seoRouteEvents.Object,
            Options.Create(new SsrOptions { InternalToken = configuredToken ?? string.Empty }));
        var context = new DefaultHttpContext();
        if (providedToken is not null)
            context.Request.Headers[SsrOptions.InternalTokenHeaderName] = providedToken;
        controller.ControllerContext = new ControllerContext { HttpContext = context };
        return controller;
    }

    private static RequestMetricReportItem MetricItem(
        DateTimeOffset bucket, string? route, string? method = "GET", int status = 200,
        int count = 1, long totalDurationMs = 10, int maxDurationMs = 10) =>
        new(bucket, route, method, status, count, totalDurationMs, maxDurationMs);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("wrong-token")]
    [InlineData("ssr-internal-test-token-0123456789abcdXX")]
    public async Task 令牌缺失或错误_两条上报接口均拒绝且不写入(string? providedToken)
    {
        var metrics = new Mock<IRequestMetricsRecorder>();
        var seo = new Mock<ISeoRouteEventRecorder>();
        var controller = CreateController(metrics, seo, providedToken);
        var now = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var ex1 = await Assert.ThrowsAsync<BusinessException>(() =>
            controller.ReportRequestMetrics(
                new RequestMetricsReportRequest([MetricItem(now, "/api/posts")]), CancellationToken.None));
        var ex2 = await Assert.ThrowsAsync<BusinessException>(() =>
            controller.ReportSeoRouteEvents(
                new SeoRouteEventsReportRequest([new SeoRouteEventReportItem(now, "/old", 301, null, null)]),
                CancellationToken.None));

        Assert.Equal(ErrorCodes.Unauthorized, ex1.Code);
        Assert.Equal(ErrorCodes.Unauthorized, ex2.Code);
        metrics.VerifyNoOtherCalls();
        seo.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task 未配置内部令牌_即使请求带正确值也拒绝()
    {
        var metrics = new Mock<IRequestMetricsRecorder>();
        var seo = new Mock<ISeoRouteEventRecorder>();
        var controller = CreateController(metrics, seo, providedToken: Token, configuredToken: null);

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            controller.ReportRequestMetrics(
                new RequestMetricsReportRequest([MetricItem(DateTimeOffset.UtcNow, "/api/posts")]),
                CancellationToken.None));

        Assert.Equal(ErrorCodes.Unauthorized, ex.Code);
        metrics.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task 请求指标上报_规范化路由方法与状态计数_跳过空路由()
    {
        var metrics = new Mock<IRequestMetricsRecorder>();
        IReadOnlyList<RequestMetricSample>? captured = null;
        metrics.Setup(r => r.RecordBatchAsync(
                It.IsAny<IReadOnlyList<RequestMetricSample>>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<RequestMetricSample>, CancellationToken>((samples, _) => captured = samples)
            .Returns(Task.CompletedTask);
        var seo = new Mock<ISeoRouteEventRecorder>();
        var controller = CreateController(metrics, seo);
        var bucket = new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.FromHours(8));
        var longRoute = "/" + new string('a', 250);

        var result = await controller.ReportRequestMetrics(
            new RequestMetricsReportRequest(
            [
                MetricItem(bucket, "/api/posts/{id}?page=2#frag", "post", 201, 0, -5, -1),
                MetricItem(bucket, "   ", "GET", 200),
                MetricItem(bucket, "no-leading-slash", "  ", 999, 3, 20, 7),
                MetricItem(bucket, longRoute, "LONGMETHODNAME", 404, 2, 30, 15),
            ]),
            CancellationToken.None);

        Assert.Equal(ErrorCodes.Ok, result.Code);
        Assert.True(result.Data);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
        Assert.NotNull(captured);
        Assert.Equal(3, captured!.Count);

        var first = captured[0];
        Assert.Equal(bucket.ToUniversalTime(), first.BucketStart);
        Assert.Equal("ssr", first.Source);
        Assert.Equal("/api/posts/{id}", first.Route);
        Assert.Equal("POST", first.Method);
        Assert.Equal(201, first.Status);
        Assert.Equal(1, first.Count);
        Assert.Equal(0, first.TotalDurationMs);
        Assert.Equal(0, first.MaxDurationMs);

        var second = captured[1];
        Assert.Equal("/no-leading-slash", second.Route);
        Assert.Equal("GET", second.Method);
        Assert.Equal(500, second.Status);
        Assert.Equal(3, second.Count);
        Assert.Equal(20, second.TotalDurationMs);
        Assert.Equal(7, second.MaxDurationMs);

        var third = captured[2];
        Assert.Equal(200, third.Route.Length);
        Assert.Equal(longRoute[..200], third.Route);
        Assert.Equal("LONGMETHOD", third.Method);
        Assert.Equal(404, third.Status);
        Assert.Equal(2, third.Count);
        metrics.Verify(
            r => r.RecordBatchAsync(It.IsAny<IReadOnlyList<RequestMetricSample>>(), It.IsAny<CancellationToken>()),
            Times.Once);
        seo.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task 请求指标上报_空批次直接成功且不写库()
    {
        var metrics = new Mock<IRequestMetricsRecorder>();
        var seo = new Mock<ISeoRouteEventRecorder>();
        var controller = CreateController(metrics, seo);

        var nullItems = await controller.ReportRequestMetrics(
            new RequestMetricsReportRequest(null), CancellationToken.None);
        var emptyItems = await controller.ReportRequestMetrics(
            new RequestMetricsReportRequest([]), CancellationToken.None);

        Assert.Equal(ErrorCodes.Ok, nullItems.Code);
        Assert.True(nullItems.Data);
        Assert.Equal(ErrorCodes.Ok, emptyItems.Code);
        Assert.True(emptyItems.Data);
        metrics.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task 请求指标上报_超过200条抛4001且不写入()
    {
        var metrics = new Mock<IRequestMetricsRecorder>();
        var seo = new Mock<ISeoRouteEventRecorder>();
        var controller = CreateController(metrics, seo);
        var now = DateTimeOffset.UtcNow;
        var items = Enumerable.Range(0, 201)
            .Select(i => MetricItem(now, $"/api/items/{i}"))
            .ToArray();

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            controller.ReportRequestMetrics(new RequestMetricsReportRequest(items), CancellationToken.None));

        Assert.Equal(ErrorCodes.InvalidArgument, ex.Code);
        metrics.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task 路由事件上报_仅保留301_404_410并规范化路径与默认值()
    {
        var metrics = new Mock<IRequestMetricsRecorder>();
        var seo = new Mock<ISeoRouteEventRecorder>();
        IReadOnlyList<SeoRouteEventSample>? captured = null;
        seo.Setup(r => r.RecordBatchAsync(
                It.IsAny<IReadOnlyList<SeoRouteEventSample>>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<SeoRouteEventSample>, CancellationToken>((samples, _) => captured = samples)
            .Returns(Task.CompletedTask);
        var controller = CreateController(metrics, seo);
        var occurred = new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.FromHours(8));
        var before = DateTimeOffset.UtcNow;

        var result = await controller.ReportSeoRouteEvents(
            new SeoRouteEventsReportRequest(
            [
                new SeoRouteEventReportItem(occurred, "/old?x=1#frag", 301, " /new?y=2 ", true),
                new SeoRouteEventReportItem(occurred, "/missing", 404, null, false),
                new SeoRouteEventReportItem(occurred, "/gone", 410, null, null),
                new SeoRouteEventReportItem(occurred, "/ok", 200, null, null),
                new SeoRouteEventReportItem(occurred, "   ", 404, null, null),
                new SeoRouteEventReportItem(default, "no-slash", 404, "   ", null),
            ]),
            CancellationToken.None);
        var after = DateTimeOffset.UtcNow;

        Assert.Equal(ErrorCodes.Ok, result.Code);
        Assert.True(result.Data);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
        Assert.NotNull(captured);
        Assert.Equal(4, captured!.Count);

        var first = captured[0];
        Assert.Equal(occurred.ToUniversalTime(), first.OccurredAt);
        Assert.Equal("/old", first.Path);
        Assert.Equal(301, first.Status);
        Assert.Equal("/new?y=2", first.RedirectTo);
        Assert.Equal("ssr", first.Source);
        Assert.True(first.IsBot);

        Assert.Equal("/missing", captured[1].Path);
        Assert.Equal(404, captured[1].Status);
        Assert.Null(captured[1].RedirectTo);
        Assert.False(captured[1].IsBot);

        Assert.Equal("/gone", captured[2].Path);
        Assert.Equal(410, captured[2].Status);
        Assert.Null(captured[2].IsBot);

        var defaulted = captured[3];
        Assert.Equal("/no-slash", defaulted.Path);
        Assert.Equal(404, defaulted.Status);
        Assert.Null(defaulted.RedirectTo);
        Assert.Null(defaulted.IsBot);
        Assert.InRange(defaulted.OccurredAt, before, after);
        metrics.VerifyNoOtherCalls();
        seo.Verify(
            r => r.RecordBatchAsync(It.IsAny<IReadOnlyList<SeoRouteEventSample>>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task 路由事件上报_空批次成功_超过200条抛4001且不写入()
    {
        var metrics = new Mock<IRequestMetricsRecorder>();
        var seo = new Mock<ISeoRouteEventRecorder>();
        var controller = CreateController(metrics, seo);

        var empty = await controller.ReportSeoRouteEvents(
            new SeoRouteEventsReportRequest([]), CancellationToken.None);
        Assert.Equal(ErrorCodes.Ok, empty.Code);
        Assert.True(empty.Data);

        var now = DateTimeOffset.UtcNow;
        var items = Enumerable.Range(0, 201)
            .Select(_ => new SeoRouteEventReportItem(now, "/missing", 404, null, null))
            .ToArray();
        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            controller.ReportSeoRouteEvents(new SeoRouteEventsReportRequest(items), CancellationToken.None));

        Assert.Equal(ErrorCodes.InvalidArgument, ex.Code);
        metrics.VerifyNoOtherCalls();
        seo.VerifyNoOtherCalls();
    }
}

