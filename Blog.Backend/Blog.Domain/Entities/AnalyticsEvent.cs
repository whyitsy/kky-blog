namespace Blog.Domain.Entities
{
    /// <summary>
    /// 第一方匿名访问事件（<c>AnalyticsEvents</c> 表，只追加写）。
    ///
    /// <para><b>刻意不包含的字段</b>（隐私裁定）：<c>UserId</c>、<c>SessionId</c>、长期 IP 哈希。
    /// 本站只采集公开路由的匿名访问，登录态（管理员/作者）由前端排除；会话不落库，
    /// 由查询时按 <c>(VisitorId, 事件间隔 &gt; 30 分钟)</c> 计算。</para>
    ///
    /// <para><b>原始 IP</b>：按裁定与事件同周期保留（730 天），由保留清理任务随事件一起删除；
    /// 完整值仅 Admin 在后台访问明细/聚合中可用，不导出、不写应用日志。</para>
    ///
    /// <para>属性使用公开 setter 仅为 EF 物化与测试播种方便；正常写入路径只有采集服务，
    /// 除保留期清理外不会 UPDATE 事件。</para>
    /// </summary>
    public class AnalyticsEvent
    {
        /// <summary>内部自增主键（bigint identity）</summary>
        public long Id { get; set; }

        /// <summary>客户端生成的幂等 ID（唯一索引；重复按幂等成功处理）</summary>
        public Guid EventId { get; set; }

        /// <summary>事件类型白名单：page_view / page_leave / search_submit / search_result_click / post_click / outbound_click / web_vitals</summary>
        public string EventType { get; set; } = string.Empty;

        /// <summary>服务端接收时间（聚合基准；客户端时间不参与统计）</summary>
        public DateTimeOffset OccurredAt { get; set; }

        /// <summary>客户端时间（仅排障参考，可空）</summary>
        public DateTimeOffset? ClientAt { get; set; }

        /// <summary>一次页面浏览的关联 ID（page_view 与 page_leave 通过它关联）</summary>
        public Guid? ViewId { get; set; }

        /// <summary>访客 ID：blog_vid Cookie 或当日 HMAC 回退派生（不跨日关联回退 ID）</summary>
        public Guid VisitorId { get; set; }

        /// <summary>前端路由名（page_view 必填，其它事件可空字符串）</summary>
        public string RouteName { get; set; } = string.Empty;

        /// <summary>内容对象类型：post / collection / category / tag / home / list / search / archive / other</summary>
        public string? TargetType { get; set; }

        /// <summary>内容对象 ID（不加外键，软删后保留历史）</summary>
        public Guid? TargetId { get; set; }

        /// <summary>采集时的 slug 快照（仅用于路径分析/排障）</summary>
        public string? TargetSlug { get; set; }

        /// <summary>规范化路径（不含 query/fragment；只接受公开路由）</summary>
        public string? Path { get; set; }

        /// <summary>站内搜索 ID（search_submit / search_result_click 关联）</summary>
        public Guid? SearchId { get; set; }

        /// <summary>来源归类：direct / internal / search / social / referral / campaign</summary>
        public string SourceType { get; set; } = "direct";

        /// <summary>来源细分：搜索引擎/社交平台/外链域名/utm_source</summary>
        public string? SourceDetail { get; set; }

        /// <summary>外站（含站内）referrer 的 host（小写、去 www；已丢弃 query/fragment/userinfo）</summary>
        public string? ReferrerHost { get; set; }

        /// <summary>脱敏后的 referrer 路径（不含 query/fragment/userinfo）</summary>
        public string? ReferrerUrl { get; set; }

        public string? UtmSource { get; set; }
        public string? UtmMedium { get; set; }
        public string? UtmCampaign { get; set; }
        public string? UtmTerm { get; set; }
        public string? UtmContent { get; set; }

        /// <summary>设备类型：desktop / mobile / tablet / bot / other</summary>
        public string DeviceType { get; set; } = "other";

        /// <summary>浏览器：chrome / edge / firefox / safari / opera / ie / curl / wget / other</summary>
        public string Browser { get; set; } = "other";

        /// <summary>操作系统：windows / macos / ios / android / linux / other</summary>
        public string Os { get; set; } = "other";

        /// <summary>服务端判定是否机器人（机器人保留但不进入用户指标）</summary>
        public bool IsBot { get; set; }

        /// <summary>原始 IP（长期保留，与事件同周期 730 天；仅 Admin 可用）</summary>
        public string? IpAddress { get; set; }

        /// <summary>离线 IP 库解析的国家</summary>
        public string? Country { get; set; }

        /// <summary>离线 IP 库解析的省/州</summary>
        public string? Region { get; set; }

        /// <summary>离线 IP 库解析的城市</summary>
        public string? City { get; set; }

        /// <summary>离页停留毫秒（page_leave）</summary>
        public int? DwellMs { get; set; }

        /// <summary>最大滚动百分比 0–100（page_leave）</summary>
        public short? MaxScrollPercent { get; set; }

        /// <summary>事件特有字段（白名单校验后的 JSON；jsonb）</summary>
        public string? Properties { get; set; }

        /// <summary>
        /// 该事件的“文章打开”是否已经计入 <c>Posts.ViewCount</c>（A06/B12：由后台任务周期物化）。
        /// 非文章 page_view 事件永远保持 false 且不参与处理；只有 page_view + target_type=post
        /// 的事件会被 PostViewCountMaterializer 在事务中标记并累加，避免重复计数。
        /// </summary>
        public bool ViewCountApplied { get; set; }
    }
}
