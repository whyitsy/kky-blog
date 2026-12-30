namespace Blog.Domain.Entities
{
    /// <summary>
    /// 安全事件（登录失败 / 限流等）：只存事件类型、可选账号 Id、IP 与短枚举说明，不存邮箱、密码、请求体。
    /// 保留 180 天；原始 IP 随事件删除，不存长期 IP 哈希。
    /// </summary>
    public class SecurityEvent
    {
        public long Id { get; set; }
        public DateTimeOffset OccurredAt { get; set; }
        public string EventType { get; set; } = string.Empty;
        public Guid? AccountId { get; set; }
        public string? IpAddress { get; set; }
        public string? Detail { get; set; }
    }
}
