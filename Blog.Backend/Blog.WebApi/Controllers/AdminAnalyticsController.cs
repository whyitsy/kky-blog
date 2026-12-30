using Blog.Application.Common;
using Blog.Application.Services.Analytics;
using Blog.Application.Services.Dashboard;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Blog.WebApi.Controllers
{
    /// <summary>
    /// 后台数据看板聚合接口（仅 Admin）。
    /// 不返回完整 UA；访问明细 (visits) 按裁定返回原始 IP（仅 Admin，不缓存、不导出、不写日志）。
    /// </summary>
    [ApiController]
    [Route("api/admin/analytics")]
    [Authorize(Policy = "AdminOnly")]
    public class AdminAnalyticsController : ControllerBase
    {
        private readonly IAnalyticsAdminService _analytics;
        private readonly IDashboardService _dashboard;

        public AdminAnalyticsController(IAnalyticsAdminService analytics, IDashboardService dashboard)
        {
            _analytics = analytics;
            _dashboard = dashboard;
        }

        /// <summary>总览：PV/UV/会话/有效阅读/打开等 KPI、日/周趋势、Top 文章、来源结构</summary>
        [HttpGet("overview")]
        public async Task<ApiResponse<AnalyticsOverviewDto>> GetOverview(
            [FromQuery] string? from = null,
            [FromQuery] string? to = null,
            CancellationToken cancellationToken = default)
        {
            return ApiResponse<AnalyticsOverviewDto>.Ok(
                await _analytics.GetOverviewAsync(from, to, cancellationToken));
        }

        /// <summary>流量：来源、搜索引擎/社交/外链 Top、UTM 活动、机器人占比</summary>
        [HttpGet("traffic")]
        public async Task<ApiResponse<AnalyticsTrafficDto>> GetTraffic(
            [FromQuery] string? from = null,
            [FromQuery] string? to = null,
            CancellationToken cancellationToken = default)
        {
            return ApiResponse<AnalyticsTrafficDto>.Ok(
                await _analytics.GetTrafficAsync(from, to, cancellationToken));
        }

        /// <summary>读者：设备/浏览器/OS、地域、新/回访、活跃时段、阅读时长分桶、阅读漏斗</summary>
        [HttpGet("audience")]
        public async Task<ApiResponse<AnalyticsAudienceDto>> GetAudience(
            [FromQuery] string? from = null,
            [FromQuery] string? to = null,
            CancellationToken cancellationToken = default)
        {
            return ApiResponse<AnalyticsAudienceDto>.Ok(
                await _analytics.GetAudienceAsync(from, to, cancellationToken));
        }

        /// <summary>搜索：搜索词 Top、零结果、按 searchId 的搜索点击率、最近搜索</summary>
        [HttpGet("search")]
        public async Task<ApiResponse<AnalyticsSearchDto>> GetSearch(
            [FromQuery] string? from = null,
            [FromQuery] string? to = null,
            CancellationToken cancellationToken = default)
        {
            return ApiResponse<AnalyticsSearchDto>.Ok(
                await _analytics.GetSearchAsync(from, to, cancellationToken));
        }

        /// <summary>访问明细（分页，按时间倒序；含原始 IP、UA 解析、来源、是否机器人；不缓存）</summary>
        [HttpGet("visits")]
        public async Task<ApiResponse<AnalyticsVisitsDto>> GetVisits(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            [FromQuery] string? from = null,
            [FromQuery] string? to = null,
            [FromQuery] string? path = null,
            [FromQuery] string? source = null,
            CancellationToken cancellationToken = default)
        {
            return ApiResponse<AnalyticsVisitsDto>.Ok(
                await _analytics.GetVisitsAsync(from, to, path, source, page, pageSize, cancellationToken));
        }

        /// <summary>
        /// 内容：现有数据对象聚合（存量 KPI、近 24 个月发布节奏、分类/标签/专栏/作者分布、
        /// Top 文章、零浏览/陈旧/草稿/未使用标签）。<c>staleMonths</c> 默认 12，范围 1–120。
        /// 「历史累计浏览」为 Posts.ViewCount 旧口径，与新埋点口径分开。
        /// </summary>
        [HttpGet("content")]
        public async Task<ApiResponse<DashboardContentDto>> GetContent(
            [FromQuery] string? from = null,
            [FromQuery] string? to = null,
            [FromQuery] string? staleMonths = null,
            CancellationToken cancellationToken = default)
        {
            return ApiResponse<DashboardContentDto>.Ok(
                await _dashboard.GetContentAsync(from, to, staleMonths, cancellationToken));
        }

        /// <summary>
        /// 站内 SEO 状态：已发布文章占位 slug 计数与列表、分类/标签/专栏 slug 检查、
        /// 站点 SEO 配置是否齐全、sitemap 统计与 robots/rss 链接、SSR 404/301/410 路由事件。
        /// 不接入 Search Console/Bing/百度自动数据（裁定 B14）。
        /// </summary>
        [HttpGet("seo")]
        public async Task<ApiResponse<DashboardSeoDto>> GetSeo(CancellationToken cancellationToken = default)
        {
            return ApiResponse<DashboardSeoDto>.Ok(
                await _dashboard.GetSeoAsync(cancellationToken));
        }

        /// <summary>
        /// 运维与安全页签：采集管道健康、账号/作者/第三方绑定概览，以及 Phase 3 已接入的
        /// 请求指标（RequestMetrics）、安全事件（SecurityEvents）、SSR 路由事件（SeoRouteEvents，
        /// 本接口按所选区间统计）、操作审计（AuditLogs）。
        /// 不缓存（安全事件含保留期内完整 IP，仅 AdminOnly 可查）；不伪造数据。
        /// </summary>
        [HttpGet("ops")]
        public async Task<ApiResponse<DashboardOpsDto>> GetOps(
            [FromQuery] string? from = null,
            [FromQuery] string? to = null,
            CancellationToken cancellationToken = default)
        {
            return ApiResponse<DashboardOpsDto>.Ok(
                await _dashboard.GetOpsAsync(from, to, cancellationToken));
        }
    }
}
