using Blog.Domain.Entities;

namespace Blog.Domain.IRepository
{
    /// <summary>访问事件的只写仓储（只追加写 + 保留期清理）。</summary>
    public interface IAnalyticsEventRepository
    {
        /// <summary>
        /// 批量插入事件；<c>EventId</c> 冲突的行按幂等跳过（<c>ON CONFLICT DO NOTHING</c>）。
        /// 返回实际新插入的行数（已存在的幂等事件不计入）。
        /// </summary>
        Task<int> InsertIgnoringDuplicatesAsync(IReadOnlyCollection<AnalyticsEvent> events, CancellationToken cancellationToken = default);

        /// <summary>
        /// 删除 <paramref name="cutoff"/> 之前的事件（连同原始 IP），单次最多 <paramref name="batchSize"/> 行。
        /// 幂等、可重复调用；返回本批实际删除行数，小于批次大小时说明已清完。
        /// </summary>
        Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff, int batchSize, CancellationToken cancellationToken = default);
    }
}
