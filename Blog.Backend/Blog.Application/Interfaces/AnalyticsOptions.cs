namespace Blog.Application.Interfaces
{
    /// <summary>
    /// 第一方匿名分析配置（appsettings 的 <c>Analytics</c> 节）。
    ///
    /// <para><b>密钥</b>：<see cref="VisitorHashSecret"/> 用于无 Cookie 时按日派生访客 ID
    /// （<c>HMAC(secret, 规范化 IP + UA + 本地日期)</c>）。它不应写进仓库的生产配置，
    /// 请通过环境变量 <c>Analytics__VisitorHashSecret</c>（compose 中由
    /// <c>ANALYTICS_VISITOR_HASH_SECRET</c> 映射）注入，至少 32 字节。</para>
    /// </summary>
    public class AnalyticsOptions
    {
        public const string SectionName = "Analytics";

        /// <summary>站点时区（日期边界、自然日、周/小时分组都以它为准）。默认 Asia/Shanghai</summary>
        public string Timezone { get; set; } = "Asia/Shanghai";

        /// <summary>无 Cookie 回退访客 ID 的 HMAC 密钥（≥32 字节；生产由环境变量注入）</summary>
        public string VisitorHashSecret { get; set; } = string.Empty;

        /// <summary>本站域名（用于把站内 referrer 归类为 internal；不含端口，大小写不敏感）</summary>
        public string[] SiteHosts { get; set; } = ["www.kkynet.site", "kkynet.site"];

        /// <summary>可信反向代理网段（CIDR）。只有来自这些地址的 X-Forwarded-For 才会被采信</summary>
        public string[] TrustedProxyCidrs { get; set; } =
        [
            "127.0.0.1/32",
            "::1/128",
            "10.0.0.0/8",
            "172.16.0.0/12",
            "192.168.0.0/16",
            "fc00::/7",
            "fe80::/10",
        ];

        /// <summary>单次采集请求最多事件数</summary>
        public int MaxEventsPerRequest { get; set; } = 20;

        /// <summary>单次采集请求体上限（字节）</summary>
        public int MaxRequestBodyBytes { get; set; } = 32768;

        /// <summary>blog_vid Cookie 有效期（天）</summary>
        public int VisitorCookieDays { get; set; } = 180;

        /// <summary>blog_optout Cookie 有效期（天）</summary>
        public int OptOutCookieDays { get; set; } = 365;

        /// <summary>事件与原始 IP 保留期（天）</summary>
        public int RetentionDays { get; set; } = 730;

        /// <summary>保留清理每批删除行数</summary>
        public int RetentionBatchSize { get; set; } = 5000;

        /// <summary>保留清理任务运行间隔（分钟）</summary>
        public int RetentionIntervalMinutes { get; set; } = 360;

        /// <summary>Phase 3 请求指标保留期（天）</summary>
        public int RequestMetricsRetentionDays { get; set; } = 180;

        /// <summary>Phase 3 安全事件保留期（天；原始 IP 随行删除）</summary>
        public int SecurityEventsRetentionDays { get; set; } = 180;

        /// <summary>Phase 3 SSR 路由事件保留期（天）</summary>
        public int SeoRouteEventsRetentionDays { get; set; } = 90;

        /// <summary>Phase 3 操作审计保留期（天）</summary>
        public int AuditLogRetentionDays { get; set; } = 180;

        /// <summary>
        /// 是否运行文章打开次数的物化任务（A06/B12）：从已接受的 page_view 事件周期累加到 Posts.ViewCount。
        /// 集成测试默认关闭，避免后台任务与测试用例抢改数据；生产默认开启。
        /// </summary>
        public bool ViewCountMaterializerEnabled { get; set; } = true;

        /// <summary>文章打开计数物化间隔（秒）</summary>
        public int ViewCountMaterializerIntervalSeconds { get; set; } = 60;

        /// <summary>一次物化最多处理的事件数</summary>
        public int ViewCountMaterializerBatchSize { get; set; } = 500;

        /// <summary>聚合查询缓存 TTL（秒，1–5 分钟量级）</summary>
        public int CacheTtlSeconds { get; set; } = 120;

        /// <summary>后台查询最大日期范围（天）</summary>
        public int MaxRangeDays { get; set; } = 365;

        /// <summary>后台访问明细分页大小上限</summary>
        public int MaxPageSize { get; set; } = 100;

        /// <summary>默认查询范围（天，含今天）</summary>
        public int DefaultRangeDays { get; set; } = 30;

        /// <summary>Top N 上限</summary>
        public int TopN { get; set; } = 10;

        /// <summary>会话间隔阈值（分钟）：同一访客两次事件间隔「超过」该值即新会话</summary>
        public int SessionGapMinutes { get; set; } = 30;

        /// <summary>新访客判定窗口（天）</summary>
        public int NewVisitorWindowDays { get; set; } = 180;

        /// <summary>有效阅读的停留时长阈值（毫秒）</summary>
        public int ValidReadDwellMs { get; set; } = 10000;

        /// <summary>有效阅读的滚动深度阈值（百分比）</summary>
        public int ValidReadScrollPercent { get; set; } = 25;

        /// <summary>读完的滚动深度阈值（百分比）</summary>
        public int ReadCompleteScrollPercent { get; set; } = 90;

        /// <summary>离线 IP 地理库配置</summary>
        public AnalyticsGeoOptions Geo { get; set; } = new();

        /// <summary>
        /// 规范化并校验配置。时区无效时直接抛出（启动期失败比运行期每天算错日期好）。
        /// </summary>
        public void Normalize()
        {
            Timezone = string.IsNullOrWhiteSpace(Timezone) ? "Asia/Shanghai" : Timezone.Trim();
            try
            {
                TimeZoneInfo.FindSystemTimeZoneById(Timezone);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                throw new InvalidOperationException($"Analytics:Timezone 配置的时区无效：{Timezone}", ex);
            }

            SiteHosts = NormalizeHosts(SiteHosts);
            TrustedProxyCidrs = (TrustedProxyCidrs ?? [])
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            MaxEventsPerRequest = MaxEventsPerRequest > 0 ? MaxEventsPerRequest : 20;
            MaxRequestBodyBytes = MaxRequestBodyBytes > 0 ? MaxRequestBodyBytes : 32768;
            VisitorCookieDays = VisitorCookieDays > 0 ? VisitorCookieDays : 180;
            OptOutCookieDays = OptOutCookieDays > 0 ? OptOutCookieDays : 365;
            RetentionDays = RetentionDays > 0 ? RetentionDays : 730;
            RetentionBatchSize = RetentionBatchSize > 0 ? RetentionBatchSize : 5000;
            RetentionIntervalMinutes = RetentionIntervalMinutes > 0 ? RetentionIntervalMinutes : 360;
            RequestMetricsRetentionDays = RequestMetricsRetentionDays > 0 ? RequestMetricsRetentionDays : 180;
            SecurityEventsRetentionDays = SecurityEventsRetentionDays > 0 ? SecurityEventsRetentionDays : 180;
            SeoRouteEventsRetentionDays = SeoRouteEventsRetentionDays > 0 ? SeoRouteEventsRetentionDays : 90;
            AuditLogRetentionDays = AuditLogRetentionDays > 0 ? AuditLogRetentionDays : 180;
            ViewCountMaterializerIntervalSeconds = ViewCountMaterializerIntervalSeconds > 0
                ? ViewCountMaterializerIntervalSeconds : 60;
            ViewCountMaterializerBatchSize = ViewCountMaterializerBatchSize > 0
                ? ViewCountMaterializerBatchSize : 500;
            CacheTtlSeconds = CacheTtlSeconds > 0 ? CacheTtlSeconds : 120;
            MaxRangeDays = MaxRangeDays > 0 ? MaxRangeDays : 365;
            MaxPageSize = MaxPageSize > 0 ? MaxPageSize : 100;
            DefaultRangeDays = DefaultRangeDays > 0 ? DefaultRangeDays : 30;
            TopN = TopN > 0 ? TopN : 10;
            SessionGapMinutes = SessionGapMinutes > 0 ? SessionGapMinutes : 30;
            NewVisitorWindowDays = NewVisitorWindowDays > 0 ? NewVisitorWindowDays : 180;
            ValidReadDwellMs = ValidReadDwellMs >= 0 ? ValidReadDwellMs : 10000;
            ValidReadScrollPercent = ValidReadScrollPercent is >= 0 and <= 100 ? ValidReadScrollPercent : 25;
            ReadCompleteScrollPercent = ReadCompleteScrollPercent is >= 0 and <= 100 ? ReadCompleteScrollPercent : 90;
            Geo ??= new AnalyticsGeoOptions();
        }

        private static string[] NormalizeHosts(string[]? hosts)
        {
            var result = new List<string>();
            foreach (var raw in hosts ?? [])
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var host = raw.Trim().ToLowerInvariant();
                if (host.StartsWith("www.", StringComparison.Ordinal))
                    host = host[4..];
                if (!result.Contains(host, StringComparer.Ordinal))
                    result.Add(host);
            }
            return result.ToArray();
        }
    }

    public class AnalyticsGeoOptions
    {
        /// <summary>离线 xdb 文件路径（可空；为空时依次尝试环境变量 IP2REGION_DB_PATH 与内置随包文件）</summary>
        public string? XdbPath { get; set; }
    }
}
