namespace Blog.Domain.Entities
{
    /// <summary>
    /// 管理操作审计：记录谁在什么时间做了什么（成功的管理写操作），不记录请求体/凭据。
    /// 保留 180 天。
    /// </summary>
    public class AuditLog
    {
        public long Id { get; set; }
        public DateTimeOffset OccurredAt { get; set; }
        public Guid? ActorUserId { get; set; }
        public string Action { get; set; } = string.Empty;
        public string TargetType { get; set; } = string.Empty;
        public string? TargetId { get; set; }
        public string Summary { get; set; } = string.Empty;
    }
}
