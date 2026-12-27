namespace Blog.Application.Services.Analytics
{
    /// <summary>事件类型白名单（新增事件必须同步更新这里、文档与测试）</summary>
    public static class AnalyticsEventTypes
    {
        public const string PageView = "page_view";
        public const string PageLeave = "page_leave";
        public const string SearchSubmit = "search_submit";
        public const string SearchResultClick = "search_result_click";
        public const string PostClick = "post_click";
        public const string OutboundClick = "outbound_click";
        public const string WebVitals = "web_vitals";

        public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
        {
            PageView,
            PageLeave,
            SearchSubmit,
            SearchResultClick,
            PostClick,
            OutboundClick,
            WebVitals,
        };
    }

    /// <summary>内容对象类型白名单</summary>
    public static class AnalyticsTargetTypes
    {
        public const string Post = "post";
        public const string Collection = "collection";
        public const string Category = "category";
        public const string Tag = "tag";
        public const string Home = "home";
        public const string List = "list";
        public const string Search = "search";
        public const string Archive = "archive";
        public const string Other = "other";

        public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
        {
            Post,
            Collection,
            Category,
            Tag,
            Home,
            List,
            Search,
            Archive,
            Other,
        };
    }

    /// <summary>来源归类（服务端根据 referrer/UTM 计算）</summary>
    public static class AnalyticsSourceTypes
    {
        public const string Direct = "direct";
        public const string Internal = "internal";
        public const string Search = "search";
        public const string Social = "social";
        public const string Referral = "referral";
        public const string Campaign = "campaign";

        public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
        {
            Direct,
            Internal,
            Search,
            Social,
            Referral,
            Campaign,
        };
    }

    /// <summary>UA 解析后的设备类型取值</summary>
    public static class AnalyticsDeviceTypes
    {
        public const string Desktop = "desktop";
        public const string Mobile = "mobile";
        public const string Tablet = "tablet";
        public const string Bot = "bot";
        public const string Other = "other";
    }

    /// <summary>UA 解析后的浏览器取值</summary>
    public static class AnalyticsBrowsers
    {
        public const string Chrome = "chrome";
        public const string Edge = "edge";
        public const string Firefox = "firefox";
        public const string Safari = "safari";
        public const string Opera = "opera";
        public const string Ie = "ie";
        public const string Curl = "curl";
        public const string Wget = "wget";
        public const string Other = "other";
    }

    /// <summary>UA 解析后的操作系统取值</summary>
    public static class AnalyticsOperatingSystems
    {
        public const string Windows = "windows";
        public const string MacOs = "macos";
        public const string Ios = "ios";
        public const string Android = "android";
        public const string Linux = "linux";
        public const string Other = "other";
    }

    /// <summary>
    /// 私有路由前缀：任何事件只要带这些路径就整条拒绝、不落库。
    /// 管理员/作者页面由前端排除，这里再做一次服务端兜底（也是「服务端拒绝私密路径」的落点）。
    /// </summary>
    public static class AnalyticsPrivatePathPrefixes
    {
        public static readonly string[] Values = ["admin", "me", "login", "auth", "api"];

        public static bool IsPrivate(string path)
        {
            // path 已确保以 "/" 开头
            var trimmed = path.TrimStart('/');
            if (trimmed.Length == 0) return false;

            foreach (var prefix in Values)
            {
                if (trimmed.Equals(prefix, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (trimmed.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }
}
