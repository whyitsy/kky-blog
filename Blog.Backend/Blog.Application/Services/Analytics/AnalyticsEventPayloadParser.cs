using System.Globalization;
using System.Text;
using System.Text.Json;
using Blog.Application.Interfaces;

namespace Blog.Application.Services.Analytics
{
    /// <summary>通过校验的单条客户端事件（尚未填充服务端权威字段）</summary>
    public sealed class ParsedAnalyticsEvent
    {
        public Guid EventId { get; init; }
        public string EventType { get; init; } = string.Empty;
        public DateTimeOffset? ClientAt { get; init; }
        public Guid? ViewId { get; init; }
        public string RouteName { get; init; } = string.Empty;
        public string? TargetType { get; init; }
        public Guid? TargetId { get; init; }
        public string? TargetSlug { get; init; }
        public string? Path { get; init; }
        public Guid? SearchId { get; init; }
        public string? Referrer { get; init; }
        public AnalyticsUtmValues Utm { get; init; } = new(null, null, null, null, null);
        public int? DwellMs { get; init; }
        public short? MaxScrollPercent { get; init; }
        public IReadOnlyDictionary<string, object?> Properties { get; init; } = new Dictionary<string, object?>();
    }

    /// <summary>
    /// 采集事件校验与归一化（纯函数，便于单测与端到端测试）。
    ///
    /// <para><b>严格校验</b>：UUID 格式、事件类型白名单、字段类型与长度、path 必须是公开路由
    /// （私密前缀拒绝且不落库）、事件必填字段、Properties 白名单（未知键丢弃）。
    /// 客户端伪造的服务端字段（visitorId/ip/isBot/occurredAt/sourceType/country 等）不在读取范围内，
    /// 会被直接忽略。</para>
    ///
    /// <para><b>Properties 白名单</b>：<c>query / resultCount / source / position / from / fromPath /
    /// targetHost / reason / metric / value / rating / postId</c>，既可放在嵌套的
    /// <c>properties</c> 对象里，也可直接放在事件顶层（顶层优先）。</para>
    /// </summary>
    public static class AnalyticsEventPayloadParser
    {
        private const int MaxReferrerLength = 2000;
        private const int MaxUtmLength = 100;
        private const int MaxQueryLength = 100;
        private const int MaxDwellMs = 86_400_000;

        private static readonly string[] ExtraKeys =
        [
            "query", "resultCount", "source", "position", "from", "fromPath",
            "targetHost", "reason", "metric", "value", "rating", "postId",
        ];

        public static bool TryParse(JsonElement element, AnalyticsOptions options, out ParsedAnalyticsEvent? parsed, out string error)
        {
            parsed = null;
            error = string.Empty;

            if (element.ValueKind != JsonValueKind.Object)
            {
                error = "event_not_object";
                return false;
            }

            // ---------------- 必填：eventId / eventType
            if (!TryGetUuid(element, "eventId", required: true, out var eventId, out error) || eventId is null)
            {
                error = string.IsNullOrEmpty(error) ? "eventId_missing" : error;
                return false;
            }

            if (!element.TryGetProperty("eventType", out var eventTypeEl) ||
                eventTypeEl.ValueKind != JsonValueKind.String)
            {
                error = "eventType_invalid";
                return false;
            }
            var eventType = (eventTypeEl.GetString() ?? string.Empty).Trim().ToLowerInvariant();
            if (!AnalyticsEventTypes.All.Contains(eventType))
            {
                error = "eventType_not_allowed";
                return false;
            }

            // ---------------- 可空基础字段
            DateTimeOffset? clientAt = null;
            if (element.TryGetProperty("clientAt", out var clientAtEl) && clientAtEl.ValueKind != JsonValueKind.Null)
            {
                if (clientAtEl.ValueKind != JsonValueKind.String ||
                    !DateTimeOffset.TryParse(clientAtEl.GetString(), CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind | DateTimeStyles.AllowWhiteSpaces, out var parsedAt))
                {
                    error = "clientAt_invalid";
                    return false;
                }
                clientAt = parsedAt.ToUniversalTime();
            }

            if (!TryGetUuid(element, "viewId", required: false, out var viewId, out error)) return false;
            if (!TryGetUuid(element, "targetId", required: false, out var targetId, out error)) return false;
            if (!TryGetUuid(element, "searchId", required: false, out var searchId, out error)) return false;

            if (!TryReadString(element, "routeName", 50, out var routeName, out error)) return false;
            if (!TryReadString(element, "targetType", 24, out var targetTypeRaw, out error)) return false;
            string? targetType = null;
            if (!string.IsNullOrEmpty(targetTypeRaw))
            {
                targetType = targetTypeRaw.ToLowerInvariant();
                if (!AnalyticsTargetTypes.All.Contains(targetType))
                {
                    error = "targetType_not_allowed";
                    return false;
                }
            }

            if (!TryReadString(element, "targetSlug", 200, out var targetSlug, out error)) return false;
            if (targetSlug is not null && targetSlug.Length == 0) targetSlug = null;

            string? path = null;
            if (element.TryGetProperty("path", out var pathEl) && pathEl.ValueKind != JsonValueKind.Null)
            {
                if (pathEl.ValueKind != JsonValueKind.String)
                {
                    error = "path_not_string";
                    return false;
                }
                if (!TryNormalizePublicPath(pathEl.GetString(), out path, out error)) return false;
            }

            if (!TryReadString(element, "referrer", MaxReferrerLength, out var referrer, out error)) return false;
            if (referrer is not null && referrer.Length == 0) referrer = null;

            // ---------------- UTM（嵌套 utm 优先，兼容顶层 utmXxx）
            var utm = ReadUtm(element, out error);
            if (utm is null) return false;

            // ---------------- dwellMs / maxScrollPercent
            int? dwellMs = null;
            if (element.TryGetProperty("dwellMs", out var dwellEl) && dwellEl.ValueKind != JsonValueKind.Null)
            {
                if (dwellEl.ValueKind != JsonValueKind.Number || !dwellEl.TryGetInt32(out var d) ||
                    d < 0 || d > MaxDwellMs)
                {
                    error = "dwellMs_invalid";
                    return false;
                }
                dwellMs = d;
            }

            short? maxScrollPercent = null;
            if (element.TryGetProperty("maxScrollPercent", out var scrollEl) && scrollEl.ValueKind != JsonValueKind.Null)
            {
                if (scrollEl.ValueKind != JsonValueKind.Number || !scrollEl.TryGetInt32(out var s) ||
                    s < 0 || s > 100)
                {
                    error = "maxScrollPercent_invalid";
                    return false;
                }
                maxScrollPercent = (short)s;
            }

            // ---------------- 白名单扩展字段（properties 嵌套 + 顶层）
            var properties = ReadProperties(element, out error);
            if (properties is null) return false;

            var query = ReadQuery(properties, out error);
            if (error.Length > 0) return false;
            var resultCount = ReadResultCount(properties, out error);
            if (error.Length > 0) return false;
            var source = ReadExtraString(properties, "source", 50, out error);
            if (error.Length > 0) return false;
            var position = ReadInt(properties, "position", 0, 10_000, out error);
            if (error.Length > 0) return false;
            var from = ReadExtraString(properties, "from", 50, out error);
            if (error.Length > 0) return false;
            var fromPath = ReadPublicPathExtra(properties, "fromPath", out error);
            if (error.Length > 0) return false;
            var targetHost = ReadTargetHost(properties, out error);
            if (error.Length > 0) return false;
            var reason = ReadExtraString(properties, "reason", 30, out error);
            if (error.Length > 0) return false;
            var metric = ReadExtraString(properties, "metric", 30, out error);
            if (error.Length > 0) return false;
            var value = ReadDouble(properties, "value", out error);
            if (error.Length > 0) return false;
            var rating = ReadExtraString(properties, "rating", 20, out error);
            if (error.Length > 0) return false;
            var postIdAlias = ReadPostId(properties, out error);
            if (error.Length > 0) return false;

            // postId 是 targetId 的别名；两者都有时以 targetId 为准
            if (targetId is null && postIdAlias is not null)
            {
                targetId = postIdAlias;
                targetType ??= AnalyticsTargetTypes.Post;
            }

            // ---------------- 事件类型对应的必填约束
            switch (eventType)
            {
                case AnalyticsEventTypes.PageView:
                    if (viewId is null) return Fail("viewId_required", out error);
                    if (path is null) return Fail("path_required", out error);
                    break;

                case AnalyticsEventTypes.PageLeave:
                    if (viewId is null) return Fail("viewId_required", out error);
                    if (dwellMs is null) return Fail("dwellMs_required", out error);
                    if (maxScrollPercent is null) return Fail("maxScrollPercent_required", out error);
                    break;

                case AnalyticsEventTypes.SearchSubmit:
                    if (searchId is null) return Fail("searchId_required", out error);
                    if (query is null) return Fail("query_required", out error);
                    if (resultCount is null) return Fail("resultCount_required", out error);
                    break;

                case AnalyticsEventTypes.SearchResultClick:
                    if (searchId is null) return Fail("searchId_required", out error);
                    if (targetId is null) return Fail("postId_required", out error);
                    targetType ??= AnalyticsTargetTypes.Post;
                    break;

                case AnalyticsEventTypes.PostClick:
                    if (targetId is null) return Fail("postId_required", out error);
                    targetType ??= AnalyticsTargetTypes.Post;
                    break;

                case AnalyticsEventTypes.OutboundClick:
                    if (targetHost is null) return Fail("targetHost_required", out error);
                    break;

                case AnalyticsEventTypes.WebVitals:
                    if (metric is null) return Fail("metric_required", out error);
                    if (value is null) return Fail("value_required", out error);
                    break;
            }

            // ---------------- 只保留白名单内、已通过校验的 Properties
            var cleanProps = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (query is not null) cleanProps["query"] = query;
            if (resultCount is not null) cleanProps["resultCount"] = resultCount.Value;
            if (source is not null) cleanProps["source"] = source;
            if (position is not null) cleanProps["position"] = position.Value;
            if (from is not null) cleanProps["from"] = from;
            if (fromPath is not null) cleanProps["fromPath"] = fromPath;
            else if (eventType == AnalyticsEventTypes.OutboundClick && path is not null) cleanProps["fromPath"] = path;
            if (targetHost is not null) cleanProps["targetHost"] = targetHost;
            if (reason is not null) cleanProps["reason"] = reason;
            if (metric is not null) cleanProps["metric"] = metric;
            if (value is not null) cleanProps["value"] = value.Value;
            if (rating is not null) cleanProps["rating"] = rating;

            parsed = new ParsedAnalyticsEvent
            {
                EventId = eventId.Value,
                EventType = eventType,
                ClientAt = clientAt,
                ViewId = viewId,
                RouteName = routeName ?? string.Empty,
                TargetType = targetType,
                TargetId = targetId,
                TargetSlug = targetSlug,
                Path = path,
                SearchId = searchId,
                Referrer = referrer,
                Utm = utm,
                DwellMs = dwellMs,
                MaxScrollPercent = maxScrollPercent,
                Properties = cleanProps,
            };
            return true;
        }

        /// <summary>
        /// 公开路由路径规范化：以 <c>/</c> 开头、丢弃 query/fragment、拒绝控制字符/空白/
        /// 反斜杠/<c>..</c>/<c>//</c> 与私密前缀；长度上限 500。
        /// </summary>
        public static bool TryNormalizePublicPath(string? raw, out string? path, out string error)
        {
            path = null;
            error = string.Empty;

            if (raw is null)
            {
                error = "path_missing";
                return false;
            }

            var text = raw.Trim();
            if (text.Length == 0 || text[0] != '/')
            {
                error = "path_must_start_with_slash";
                return false;
            }

            var cut = text.IndexOfAny(['?', '#']);
            if (cut >= 0) text = text[..cut];

            if (text.Length == 0 || text.Length > 500)
            {
                error = "path_length";
                return false;
            }
            if (text.Contains("//", StringComparison.Ordinal) || text.Contains("..", StringComparison.Ordinal) ||
                text.Contains('\\'))
            {
                error = "path_invalid";
                return false;
            }
            if (text.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
            {
                error = "path_invalid_chars";
                return false;
            }
            if (text.Contains("%2e%2e", StringComparison.OrdinalIgnoreCase))
            {
                error = "path_invalid";
                return false;
            }
            if (AnalyticsPrivatePathPrefixes.IsPrivate(text))
            {
                error = "path_private";
                return false;
            }

            path = text;
            return true;
        }

        // ------------------------------------------------------------------ helpers

        private static bool Fail(string reason, out string error)
        {
            error = reason;
            return false;
        }

        private static bool TryParseUuid(string? raw, out Guid value)
        {
            value = Guid.Empty;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            // 接受标准 36 位带连字符形式或 32 位无连字符形式；拒绝花括号/括号等其它变体
            var text = raw.Trim();
            if (text.Length == 36)
                return Guid.TryParseExact(text, "D", out value) && value != Guid.Empty;
            if (text.Length == 32)
                return Guid.TryParseExact(text, "N", out value) && value != Guid.Empty;
            return false;
        }

        private static bool TryGetUuid(JsonElement obj, string name, bool required, out Guid? value, out string error)
        {
            value = null;
            error = string.Empty;
            if (!obj.TryGetProperty(name, out var el) || el.ValueKind == JsonValueKind.Null)
            {
                if (required)
                {
                    error = name + "_required";
                    return false;
                }
                return true;
            }
            if (el.ValueKind != JsonValueKind.String || !TryParseUuid(el.GetString(), out var parsed))
            {
                error = name + "_invalid";
                return false;
            }
            value = parsed;
            return true;
        }

        private static bool TryReadString(JsonElement obj, string name, int maxLength, out string? value, out string error)
        {
            value = null;
            error = string.Empty;
            if (!obj.TryGetProperty(name, out var el) || el.ValueKind == JsonValueKind.Null)
                return true;
            if (el.ValueKind != JsonValueKind.String)
            {
                error = name + "_not_string";
                return false;
            }
            var text = el.GetString() ?? string.Empty;
            if (text.Length > maxLength)
            {
                error = name + "_too_long";
                return false;
            }
            if (text.Any(char.IsControl))
            {
                error = name + "_invalid_chars";
                return false;
            }
            value = text.Trim();
            return true;
        }

        private static AnalyticsUtmValues? ReadUtm(JsonElement element, out string error)
        {
            error = string.Empty;
            string? source = null, medium = null, campaign = null, term = null, content = null;

            if (element.TryGetProperty("utm", out var utmEl) && utmEl.ValueKind != JsonValueKind.Null)
            {
                if (utmEl.ValueKind != JsonValueKind.Object)
                {
                    error = "utm_not_object";
                    return null;
                }
                if (!TryReadUtmField(utmEl, "source", out source, out error)) return null;
                if (!TryReadUtmField(utmEl, "medium", out medium, out error)) return null;
                if (!TryReadUtmField(utmEl, "campaign", out campaign, out error)) return null;
                if (!TryReadUtmField(utmEl, "term", out term, out error)) return null;
                if (!TryReadUtmField(utmEl, "content", out content, out error)) return null;
            }

            // 兼容扁平的 utmSource/utmMedium/...（仅当嵌套对应值为空时采用）
            source ??= ReadFlatUtm(element, "utmSource", out error);
            if (error.Length > 0) return null;
            medium ??= ReadFlatUtm(element, "utmMedium", out error);
            if (error.Length > 0) return null;
            campaign ??= ReadFlatUtm(element, "utmCampaign", out error);
            if (error.Length > 0) return null;
            term ??= ReadFlatUtm(element, "utmTerm", out error);
            if (error.Length > 0) return null;
            content ??= ReadFlatUtm(element, "utmContent", out error);
            if (error.Length > 0) return null;

            return new AnalyticsUtmValues(
                NormalizeUtm(source, lowercase: true),
                NormalizeUtm(medium, lowercase: true),
                NormalizeUtm(campaign, lowercase: false),
                NormalizeUtm(term, lowercase: false),
                NormalizeUtm(content, lowercase: false));
        }

        private static bool TryReadUtmField(JsonElement obj, string name, out string? value, out string error)
        {
            value = null;
            error = string.Empty;
            if (!obj.TryGetProperty(name, out var el) || el.ValueKind == JsonValueKind.Null) return true;
            if (el.ValueKind != JsonValueKind.String)
            {
                error = "utm_" + name + "_not_string";
                return false;
            }
            var text = el.GetString() ?? string.Empty;
            if (text.Length > MaxUtmLength)
            {
                error = "utm_" + name + "_too_long";
                return false;
            }
            if (text.Any(char.IsControl))
            {
                error = "utm_" + name + "_invalid_chars";
                return false;
            }
            value = text.Trim();
            return true;
        }

        private static string? ReadFlatUtm(JsonElement element, string name, out string error)
        {
            error = string.Empty;
            if (!element.TryGetProperty(name, out var el) || el.ValueKind == JsonValueKind.Null) return null;
            if (el.ValueKind != JsonValueKind.String)
            {
                error = name + "_not_string";
                return null;
            }
            var text = el.GetString() ?? string.Empty;
            if (text.Length > MaxUtmLength)
            {
                error = name + "_too_long";
                return null;
            }
            if (text.Any(char.IsControl))
            {
                error = name + "_invalid_chars";
                return null;
            }
            return text.Trim();
        }

        private static string? NormalizeUtm(string? value, bool lowercase)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var text = value.Trim();
            return lowercase ? text.ToLowerInvariant() : text;
        }

        private static Dictionary<string, JsonElement>? ReadProperties(JsonElement element, out string error)
        {
            error = string.Empty;
            var extras = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

            if (element.TryGetProperty("properties", out var propsEl) && propsEl.ValueKind != JsonValueKind.Null)
            {
                if (propsEl.ValueKind != JsonValueKind.Object)
                {
                    error = "properties_not_object";
                    return null;
                }
                foreach (var key in ExtraKeys)
                {
                    if (propsEl.TryGetProperty(key, out var value))
                        extras[key] = value;
                }
            }

            // 顶层同名键优先（兼容扁平 payload）
            foreach (var key in ExtraKeys)
            {
                if (element.TryGetProperty(key, out var value))
                    extras[key] = value;
            }

            return extras;
        }

        private static string? ReadQuery(Dictionary<string, JsonElement> extras, out string error)
        {
            error = string.Empty;
            if (!extras.TryGetValue("query", out var el) || el.ValueKind == JsonValueKind.Null) return null;
            if (el.ValueKind != JsonValueKind.String)
            {
                error = "query_not_string";
                return null;
            }
            return SanitizeQuery(el.GetString());
        }

        /// <summary>搜索词：去首尾空白、控制字符过滤、折叠空白、最长 100 字符（服务端截断）</summary>
        public static string? SanitizeQuery(string? raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            var builder = new StringBuilder(Math.Min(raw.Length, MaxQueryLength));
            var lastWasSpace = false;
            foreach (var ch in raw)
            {
                if (char.IsWhiteSpace(ch))
                {
                    // 制表符/换行等空白（同时也是控制字符）统一折叠成单个空格
                    if (!lastWasSpace && builder.Length > 0)
                    {
                        builder.Append(' ');
                        lastWasSpace = true;
                    }
                    continue;
                }
                if (char.IsControl(ch)) continue;
                builder.Append(ch);
                lastWasSpace = false;
                if (builder.Length >= MaxQueryLength) break;
            }
            var text = builder.ToString().Trim();
            return text.Length == 0 ? null : text;
        }

        private static int? ReadResultCount(Dictionary<string, JsonElement> extras, out string error)
        {
            error = string.Empty;
            if (!extras.TryGetValue("resultCount", out var el) || el.ValueKind == JsonValueKind.Null) return null;
            if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt32(out var value) ||
                value < 0 || value > 1_000_000)
            {
                error = "resultCount_invalid";
                return null;
            }
            return value;
        }

        private static int? ReadInt(Dictionary<string, JsonElement> extras, string name, int min, int max, out string error)
        {
            error = string.Empty;
            if (!extras.TryGetValue(name, out var el) || el.ValueKind == JsonValueKind.Null) return null;
            if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt32(out var value) || value < min || value > max)
            {
                error = name + "_invalid";
                return null;
            }
            return value;
        }

        private static double? ReadDouble(Dictionary<string, JsonElement> extras, string name, out string error)
        {
            error = string.Empty;
            if (!extras.TryGetValue(name, out var el) || el.ValueKind == JsonValueKind.Null) return null;
            if (el.ValueKind != JsonValueKind.Number || !el.TryGetDouble(out var value) || !double.IsFinite(value))
            {
                error = name + "_invalid";
                return null;
            }
            return value;
        }

        private static string? ReadExtraString(Dictionary<string, JsonElement> extras, string name, int maxLength, out string error)
        {
            error = string.Empty;
            if (!extras.TryGetValue(name, out var el) || el.ValueKind == JsonValueKind.Null) return null;
            if (el.ValueKind != JsonValueKind.String)
            {
                error = name + "_not_string";
                return null;
            }
            var text = el.GetString() ?? string.Empty;
            if (text.Length > maxLength)
            {
                error = name + "_too_long";
                return null;
            }
            if (text.Any(char.IsControl))
            {
                error = name + "_invalid_chars";
                return null;
            }
            text = text.Trim();
            return text.Length == 0 ? null : text;
        }

        private static string? ReadPublicPathExtra(Dictionary<string, JsonElement> extras, string name, out string error)
        {
            error = string.Empty;
            if (!extras.TryGetValue(name, out var el) || el.ValueKind == JsonValueKind.Null) return null;
            if (el.ValueKind != JsonValueKind.String)
            {
                error = name + "_not_string";
                return null;
            }
            if (!TryNormalizePublicPath(el.GetString(), out var path, out var pathError))
            {
                error = name + "_" + pathError;
                return null;
            }
            return path;
        }

        private static Guid? ReadPostId(Dictionary<string, JsonElement> extras, out string error)
        {
            error = string.Empty;
            if (!extras.TryGetValue("postId", out var el) || el.ValueKind == JsonValueKind.Null) return null;
            if (el.ValueKind != JsonValueKind.String || !TryParseUuid(el.GetString(), out var id))
            {
                error = "postId_invalid";
                return null;
            }
            return id;
        }

        private static string? ReadTargetHost(Dictionary<string, JsonElement> extras, out string error)
        {
            error = string.Empty;
            if (!extras.TryGetValue("targetHost", out var el) || el.ValueKind == JsonValueKind.Null) return null;
            if (el.ValueKind != JsonValueKind.String)
            {
                error = "targetHost_not_string";
                return null;
            }
            var raw = (el.GetString() ?? string.Empty).Trim();
            if (raw.Length == 0 || raw.Length > 2048)
            {
                error = "targetHost_invalid";
                return null;
            }

            var candidate = raw;
            if (Uri.TryCreate(raw, UriKind.Absolute, out var uri) &&
                (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                 uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            {
                candidate = uri.Host;
            }
            else if (raw.Contains("://", StringComparison.Ordinal))
            {
                error = "targetHost_invalid";
                return null;
            }
            else
            {
                var cut = candidate.IndexOfAny(['/', '?', '#']);
                if (cut >= 0) candidate = candidate[..cut];
            }

            var host = TrafficSourceClassifier.NormalizeHost(candidate);
            if (host is null || !host.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' or ':'))
            {
                error = "targetHost_invalid";
                return null;
            }
            return host;
        }
    }
}
