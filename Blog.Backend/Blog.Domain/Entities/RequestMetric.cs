namespace Blog.Domain.Entities
{
    /// <summary>
    /// 请求指标聚合（WebApi 中间件与 SSR 服务上报）：按小时桶 + 来源 + 路由模板 + 方法 + 状态码聚合。
    /// 不含 IP / UA / 原始 query；保留 180 天（由保留清理任务删除）。
    /// </summary>
    public class RequestMetric
    {
        public long Id { get; set; }
        public DateTimeOffset BucketStart { get; set; }
        public string Source { get; set; } = string.Empty;
        public string Route { get; set; } = string.Empty;
        public string Method { get; set; } = string.Empty;
        public int Status { get; set; }
        public int Count { get; set; }
        public long TotalDurationMs { get; set; }
        public int MaxDurationMs { get; set; }
    }
}
