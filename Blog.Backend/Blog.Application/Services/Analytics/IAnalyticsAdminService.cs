namespace Blog.Application.Services.Analytics
{
    /// <summary>后台（AdminOnly）分析查询服务：区间校验、聚合编排、短缓存</summary>
    public interface IAnalyticsAdminService
    {
        Task<AnalyticsOverviewDto> GetOverviewAsync(string? from, string? to, CancellationToken cancellationToken = default);

        Task<AnalyticsTrafficDto> GetTrafficAsync(string? from, string? to, CancellationToken cancellationToken = default);

        Task<AnalyticsAudienceDto> GetAudienceAsync(string? from, string? to, CancellationToken cancellationToken = default);

        Task<AnalyticsSearchDto> GetSearchAsync(string? from, string? to, CancellationToken cancellationToken = default);

        Task<AnalyticsVisitsDto> GetVisitsAsync(
            string? from, string? to, string? path, string? source, int page, int pageSize,
            CancellationToken cancellationToken = default);
    }
}
