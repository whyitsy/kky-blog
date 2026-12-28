using System.Text.Json;

namespace Blog.Application.Services.Analytics
{
    /// <summary>匿名采集服务（校验、去重、服务端权威字段填充、批量写入）</summary>
    public interface IAnalyticsCollectService
    {
        /// <summary>
        /// 采集一批事件（调用方已完成 JSON 解析与批量上限校验）。
        /// 单条坏事件只计入 rejected，不影响同批其它事件；数据库写入失败会抛出异常，由中间件转为 5xxx。
        /// </summary>
        Task<AnalyticsCollectResultDto> CollectAsync(
            IReadOnlyList<JsonElement> events, Guid visitorId, CancellationToken cancellationToken = default);
    }
}
