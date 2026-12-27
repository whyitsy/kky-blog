namespace Blog.Application.Services.Analytics
{
    /// <summary>清洗后的 UTM 值（source/medium 已小写；空值归一为 null）</summary>
    public sealed record AnalyticsUtmValues(
        string? Source,
        string? Medium,
        string? Campaign,
        string? Term,
        string? Content);

    /// <summary>来源归类结果（服务端权威字段）</summary>
    public sealed record TrafficSourceResult(
        string SourceType,
        string? SourceDetail,
        string? ReferrerHost,
        string? ReferrerUrl);

    /// <summary>
    /// 来源归类：<c>campaign</c>（有任一有效 UTM）优先于其它；
    /// 其次是 <c>internal</c>（站内 referrer）、<c>search</c>（搜索引擎白名单）、
    /// <c>social</c>（社交平台白名单）、<c>referral</c>（其它外站）、<c>direct</c>（无 referrer）。
    ///
    /// <para>referrer 只保留 host 与脱敏 path：丢弃 query、fragment、userinfo，
    /// 永不把完整来源 URL（可能含敏感查询参数）写入数据库。</para>
    /// </summary>
    public static class TrafficSourceClassifier
    {
        private static readonly (string Domain, string Label)[] SearchEngines =
        [
            ("bing.com", "bing"),
            ("baidu.com", "baidu"),
            ("sogou.com", "sogou"),
            ("so.com", "so"),
            ("sm.cn", "shenma"),
            ("duckduckgo.com", "duckduckgo"),
            ("yandex.com", "yandex"),
            ("yandex.ru", "yandex"),
            ("naver.com", "naver"),
            ("search.yahoo.com", "yahoo"),
            ("yahoo.com", "yahoo"),
            ("ecosia.org", "ecosia"),
            ("startpage.com", "startpage"),
            ("search.brave.com", "brave"),
            ("qwant.com", "qwant"),
            ("ask.com", "ask"),
        ];

        private static readonly (string Domain, string Label)[] SocialSites =
        [
            ("github.com", "github"),
            ("gist.github.com", "github"),
            ("weixin.qq.com", "wechat"),
            ("wechat.com", "wechat"),
            ("weibo.com", "weibo"),
            ("weibo.cn", "weibo"),
            ("zhihu.com", "zhihu"),
            ("bilibili.com", "bilibili"),
            ("b23.tv", "bilibili"),
            ("twitter.com", "twitter"),
            ("x.com", "twitter"),
            ("t.co", "twitter"),
            ("facebook.com", "facebook"),
            ("fb.com", "facebook"),
            ("instagram.com", "instagram"),
            ("reddit.com", "reddit"),
            ("linkedin.com", "linkedin"),
            ("lnkd.in", "linkedin"),
            ("t.me", "telegram"),
            ("telegram.org", "telegram"),
            ("telegram.me", "telegram"),
            ("discord.com", "discord"),
            ("discord.gg", "discord"),
            ("youtube.com", "youtube"),
            ("youtu.be", "youtube"),
            ("news.ycombinator.com", "hackernews"),
            ("ycombinator.com", "hackernews"),
            ("douyin.com", "douyin"),
            ("toutiao.com", "toutiao"),
            ("juejin.cn", "juejin"),
            ("csdn.net", "csdn"),
            ("cnblogs.com", "cnblogs"),
            ("v2ex.com", "v2ex"),
            ("pinterest.com", "pinterest"),
            ("threads.net", "threads"),
        ];

        public static TrafficSourceResult Classify(
            string? rawReferrer,
            AnalyticsUtmValues utm,
            IReadOnlyCollection<string> siteHosts,
            string? currentHost)
        {
            var (host, path, isInternalPath) = SanitizeReferrer(rawReferrer);

            var siteSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var candidate in siteHosts)
            {
                var normalized = NormalizeHost(candidate);
                if (normalized is not null) siteSet.Add(normalized);
            }
            var current = NormalizeHost(currentHost);
            if (current is not null) siteSet.Add(current);

            var hasUtm = !string.IsNullOrWhiteSpace(utm.Source)
                         || !string.IsNullOrWhiteSpace(utm.Medium)
                         || !string.IsNullOrWhiteSpace(utm.Campaign)
                         || !string.IsNullOrWhiteSpace(utm.Term)
                         || !string.IsNullOrWhiteSpace(utm.Content);

            string sourceType;
            string? detail;

            if (hasUtm)
            {
                sourceType = AnalyticsSourceTypes.Campaign;
                detail = Truncate(FirstNonEmpty(utm.Source, utm.Medium, utm.Campaign), 100);
            }
            else if (isInternalPath || (host is not null && siteSet.Contains(host)))
            {
                sourceType = AnalyticsSourceTypes.Internal;
                detail = null;
            }
            else if (host is null)
            {
                sourceType = AnalyticsSourceTypes.Direct;
                detail = null;
            }
            else if (TryMatchSearch(host, out var engine))
            {
                sourceType = AnalyticsSourceTypes.Search;
                detail = engine;
            }
            else if (TryMatchSocial(host, out var social))
            {
                sourceType = AnalyticsSourceTypes.Social;
                detail = social;
            }
            else
            {
                sourceType = AnalyticsSourceTypes.Referral;
                detail = Truncate(host, 100);
            }

            return new TrafficSourceResult(sourceType, detail, host, path);
        }

        /// <summary>
        /// 清洗 referrer：只返回小写 host（去 www）、脱敏 path（无 query/fragment/userinfo）以及
        /// 是否站内相对路径。非法值按「无 referrer」处理（direct），不抛异常。
        /// </summary>
        public static (string? Host, string? Path, bool IsInternalPath) SanitizeReferrer(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return (null, null, false);
            var text = raw.Trim();
            if (text.Length > 2000) text = text[..2000];

            if (text.StartsWith('/'))
            {
                // 协议相对地址 //host/path 按外站处理；单个 "/" 开头按站内相对路径
                if (text.StartsWith("//", StringComparison.Ordinal))
                {
                    if (Uri.TryCreate("https:" + text, UriKind.Absolute, out var protocolRelative))
                        return (NormalizeHost(protocolRelative.Host), SanitizePath(protocolRelative.AbsolutePath), false);
                    return (null, null, false);
                }

                return (null, SanitizePath(text), true);
            }

            if (Uri.TryCreate(text, UriKind.Absolute, out var uri) &&
                (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                 uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            {
                return (NormalizeHost(uri.Host), SanitizePath(uri.AbsolutePath), false);
            }

            return (null, null, false);
        }

        /// <summary>
        /// 只保留 path：去掉 query/fragment/用户信息；长度截断到 1000。
        /// 私密路径（/admin、/me、/login、/auth、/api）返回 null —— 私密路径不落库。
        /// </summary>
        public static string? SanitizePath(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var text = raw.Trim();
            var cut = text.IndexOfAny(['?', '#']);
            if (cut >= 0) text = text[..cut];
            if (!text.StartsWith('/')) return null;
            var cleaned = new string(text.Where(c => !char.IsControl(c)).ToArray());
            if (cleaned.Length == 0) return null;
            if (AnalyticsPrivatePathPrefixes.IsPrivate(cleaned)) return null;
            return cleaned.Length > 1000 ? cleaned[..1000] : cleaned;
        }

        /// <summary>小写、去端口/方括号/末尾点、去前导 www</summary>
        public static string? NormalizeHost(string? host)
        {
            if (string.IsNullOrWhiteSpace(host)) return null;
            var text = host.Trim().ToLowerInvariant();
            if (text.StartsWith('['))
            {
                var close = text.IndexOf(']');
                if (close > 0) text = text[1..close];
            }
            else
            {
                var colon = text.LastIndexOf(':');
                if (colon > 0 && text.Count(c => c == ':') == 1)
                    text = text[..colon];
            }
            text = text.TrimEnd('.');
            if (text.StartsWith("www.", StringComparison.Ordinal)) text = text[4..];
            if (text.Length == 0 || text.Length > 253) return null;
            return text;
        }

        private static bool TryMatchSearch(string host, out string label)
        {
            // google 系：google.com / google.co.jp / google.com.hk / www.google.de ...
            if (host == "google.com" || host.EndsWith(".google.com", StringComparison.Ordinal) ||
                host.StartsWith("google.", StringComparison.Ordinal))
            {
                label = "google";
                return true;
            }
            foreach (var (domain, name) in SearchEngines)
            {
                if (HostMatches(host, domain))
                {
                    label = name;
                    return true;
                }
            }
            label = string.Empty;
            return false;
        }

        private static bool TryMatchSocial(string host, out string label)
        {
            foreach (var (domain, name) in SocialSites)
            {
                if (HostMatches(host, domain))
                {
                    label = name;
                    return true;
                }
            }
            label = string.Empty;
            return false;
        }

        private static bool HostMatches(string host, string domain) =>
            host.Equals(domain, StringComparison.Ordinal) ||
            host.EndsWith("." + domain, StringComparison.Ordinal);

        private static string? FirstNonEmpty(params string?[] values) =>
            values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

        private static string? Truncate(string? value, int max)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var text = value.Trim();
            return text.Length > max ? text[..max] : text;
        }
    }
}
