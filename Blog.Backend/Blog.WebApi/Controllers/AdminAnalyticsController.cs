using Blog.Application.Common;
using Blog.Application.Services.Analytics;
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

        public AdminAnalyticsController(IAnalyticsAdminService analytics)
        {
            _analytics = analytics;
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
    }
}
