namespace Blog.Domain.Entities
{
    /// <summary>
    /// 公开页 SSR 的失败/重定向记录（301/404/410）：只存规范化后的路径（不含 query）、状态、跳转目标与可选机器人标记。
    /// 保留 90 天。
    /// </summary>
    public class SeoRouteEvent
    {
        public long Id { get; set; }
        public DateTimeOffset OccurredAt { get; set; }
        public string Path { get; set; } = string.Empty;
        public int Status { get; set; }
        public string? RedirectTo { get; set; }
        public string Source { get; set; } = "ssr";
        public bool? IsBot { get; set; }
    }
}
