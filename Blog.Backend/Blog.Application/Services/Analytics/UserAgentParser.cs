namespace Blog.Application.Services.Analytics
{
    public sealed record UserAgentInfo(bool IsBot, string DeviceType, string Browser, string Os);

    /// <summary>
    /// 轻量 UA 解析（不引入第三方 UA 库、不长期存储完整 UA）：
    /// 识别常见桌面/移动/平板浏览器与操作系统，并识别爬虫、健康检查与明显无头请求。
    /// 解析失败时落到 <c>other</c>，绝不抛异常。
    /// </summary>
    public static class UserAgentParser
    {
        /// <summary>明显的机器人/爬虫/脚本/健康检查 UA 片段（小写匹配）</summary>
        private static readonly string[] BotMarkers =
        [
            "+http", "crawler", "spider", "slurp",
            "googlebot", "bingbot", "bingpreview", "baiduspider", "yandexbot", "duckduckbot",
            "applebot", "sogou", "360spider", "bytespider", "petalbot", "semrushbot", "ahrefsbot",
            "mj12bot", "dotbot", "gptbot", "claudebot", "ccbot", "facebookexternalhit",
            "twitterbot", "linkedinbot", "slackbot", "telegrambot", "discordbot", "pinterestbot",
            "redditbot", "headlesschrome", "headless", "phantomjs", "puppeteer",
            "playwright", "selenium", "webdriver", "lighthouse", "pagespeed",
            "curl/", "wget/", "python-requests", "python-urllib", "aiohttp", "httpx",
            "go-http-client", "okhttp", "apache-httpclient", "libwww-perl",
            "postmanruntime", "insomnia", "httpclient", "node-fetch", "undici", "axios/",
            "scrapy", "kube-probe", "elb-healthchecker", "googlehc", "healthcheck", "health-check",
            "haproxy", "prometheus", "blackbox-exporter", "uptimerobot", "statuscake", "pingdom",
            "newrelic", "datadog", "censys", "masscan", "nmap", "zgrab", "nuclei", "sqlmap",
            "meta-externalagent", "amazonbot", "perplexitybot",
        ];

        public static UserAgentInfo Parse(string? userAgent)
        {
            var ua = (userAgent ?? string.Empty).Trim();
            if (ua.Length == 0)
            {
                return new UserAgentInfo(
                    true,
                    AnalyticsDeviceTypes.Bot,
                    AnalyticsBrowsers.Other,
                    AnalyticsOperatingSystems.Other);
            }

            var isBot = IsBot(ua);
            var browser = ParseBrowser(ua);
            var os = ParseOs(ua);

            if (isBot)
            {
                return new UserAgentInfo(true, AnalyticsDeviceTypes.Bot, browser, os);
            }

            return new UserAgentInfo(false, ParseDevice(ua), browser, os);
        }

        private static bool IsBot(string ua)
        {
            foreach (var marker in BotMarkers)
            {
                if (ua.Contains(marker, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string ParseBrowser(string ua)
        {
            if (Contains(ua, "curl/")) return AnalyticsBrowsers.Curl;
            if (Contains(ua, "wget/")) return AnalyticsBrowsers.Wget;
            if (Contains(ua, "Edg/") || Contains(ua, "EdgA/") || Contains(ua, "EdgiOS/") || Contains(ua, "Edge/"))
                return AnalyticsBrowsers.Edge;
            if (Contains(ua, "OPR/") || Contains(ua, "Opera"))
                return AnalyticsBrowsers.Opera;
            if (Contains(ua, "Chrome/") || Contains(ua, "CriOS/") || Contains(ua, "Chromium/"))
                return AnalyticsBrowsers.Chrome;
            if (Contains(ua, "Firefox/") || Contains(ua, "FxiOS/"))
                return AnalyticsBrowsers.Firefox;
            if (Contains(ua, "MSIE ") || Contains(ua, "Trident/"))
                return AnalyticsBrowsers.Ie;
            if (Contains(ua, "Safari/"))
                return AnalyticsBrowsers.Safari;
            return AnalyticsBrowsers.Other;
        }

        private static string ParseOs(string ua)
        {
            if (Contains(ua, "Windows Phone") || Contains(ua, "Windows NT") || Contains(ua, "Win64") ||
                Contains(ua, "WOW64"))
                return AnalyticsOperatingSystems.Windows;
            if (Contains(ua, "iPhone") || Contains(ua, "iPad") || Contains(ua, "iPod") ||
                Contains(ua, "CPU OS") || Contains(ua, "CPU iPhone OS"))
                return AnalyticsOperatingSystems.Ios;
            if (Contains(ua, "Android"))
                return AnalyticsOperatingSystems.Android;
            if (Contains(ua, "Mac OS X") || Contains(ua, "Macintosh"))
                return AnalyticsOperatingSystems.MacOs;
            if (Contains(ua, "CrOS") || Contains(ua, "Linux") || Contains(ua, "X11"))
                return AnalyticsOperatingSystems.Linux;
            return AnalyticsOperatingSystems.Other;
        }

        private static string ParseDevice(string ua)
        {
            if (Contains(ua, "iPad") || Contains(ua, "Tablet") || Contains(ua, "PlayBook") ||
                Contains(ua, "Silk"))
                return AnalyticsDeviceTypes.Tablet;
            if (Contains(ua, "Android") && !Contains(ua, "Mobile"))
                return AnalyticsDeviceTypes.Tablet;
            if (Contains(ua, "Mobile") || Contains(ua, "iPhone") || Contains(ua, "iPod") ||
                Contains(ua, "Windows Phone") || Contains(ua, "BlackBerry") || Contains(ua, "Opera Mini"))
                return AnalyticsDeviceTypes.Mobile;
            if (Contains(ua, "Windows NT") || Contains(ua, "Macintosh") || Contains(ua, "X11") ||
                Contains(ua, "Linux") || Contains(ua, "CrOS"))
                return AnalyticsDeviceTypes.Desktop;
            return AnalyticsDeviceTypes.Other;
        }

        private static bool Contains(string haystack, string needle) =>
            haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);
    }
}
