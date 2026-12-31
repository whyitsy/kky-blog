namespace Blog.Application.Services.Dashboard
{
    /// <summary>
    /// 后台数据看板（AdminOnly）中「现有内容数据 / 站内 SEO / 采集管道占位」部分。
    /// 事件口径的 PV/UV/趋势等仍由 <see cref="Analytics.IAnalyticsAdminService"/> 提供。
    /// </summary>
    public interface IDashboardService
    {
        /// <summary>内容：存量 KPI、发布节奏、分类/标签/专栏/作者分布、Top 与异常内容</summary>
        Task<DashboardContentDto> GetContentAsync(
            string? from, string? to, string? staleMonths, CancellationToken cancellationToken = default);

        /// <summary>站内 SEO 状态（占位 slug 统计、站点配置、sitemap/robots 链接与 SSR 路由事件；无 GSC）</summary>
        Task<DashboardSeoDto> GetSeoAsync(CancellationToken cancellationToken = default);

        /// <summary>运维与安全页签的现有数据（采集管道健康 + 账号/作者/第三方绑定概览 + Phase 3 占位）</summary>
        Task<DashboardOpsDto> GetOpsAsync(
            string? from, string? to, CancellationToken cancellationToken = default);
    }
}
