using System.Text;
using System.Text.RegularExpressions;
using Blog.Application.Common.Exceptions;

namespace Blog.Application.Common
{
    /// <summary>
    /// slug 的**唯一**规范化/校验/生成规则（文章、分类、标签共用）。
    ///
    /// <para><b>规则</b></para>
    /// 去首尾空白 → 转小写 → 只允许小写字母、数字与单中划线（<c>^[a-z0-9]+(?:-[a-z0-9]+)*$</c>）
    /// → 长度上限 200。与专栏（<c>Collection.Slug</c>）原有的规则保持一致。
    ///
    /// <para><b>为什么 fallback 是确定性的</b></para>
    /// DeepSeek 未配置或请求失败时，新内容不能被阻塞发布，因此用实体 Id 生成
    /// <c>post-{12位hex}</c> / <c>category-{12位hex}</c> / <c>tag-{12位hex}</c>。
    /// 只要 Id 不变，同一实体每次得到的 fallback 都相同；后台回填接口也据此
    /// （<see cref="IsFallback"/>）识别「仍是占位形态」的存量 slug。
    /// </summary>
    public static class SlugRules
    {
        /// <summary>slug 长度上限（与数据库列宽 200 一致）</summary>
        public const int MaxLength = FieldLimits.SlugMaxLength;

        /// <summary>DeepSeek 生成结果的期望上限：短英文 kebab-case（校验仍以 <see cref="MaxLength"/> 为准）</summary>
        public const int GeneratedMaxLength = 80;

        /// <summary>slug 形状：小写字母/数字开头结尾，中间用单中划线连接</summary>
        private static readonly Regex Pattern = new(
            @"^[a-z0-9]+(?:-[a-z0-9]+)*$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>文章 fallback 前缀</summary>
        public const string PostFallbackPrefix = "post";

        /// <summary>分类 fallback 前缀</summary>
        public const string CategoryFallbackPrefix = "category";

        /// <summary>标签 fallback 前缀</summary>
        public const string TagFallbackPrefix = "tag";

        /// <summary>去首尾空白并转小写（不校验字符集）</summary>
        public static string Normalize(string? slug) => (slug ?? string.Empty).Trim().ToLowerInvariant();

        /// <summary>可选文本归一化：空白视为「未填」返回 null，其余 Trim</summary>
        public static string? NormalizeOptional(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        /// <summary>是否为合法 slug（调用方应先 <see cref="Normalize"/>）</summary>
        public static bool IsValid(string? slug) =>
            !string.IsNullOrEmpty(slug)
            && slug.Length <= MaxLength
            && Pattern.IsMatch(slug);

        /// <summary>
        /// 显式传入的 slug 校验：非法直接 4001。返回归一化后的值。
        /// </summary>
        public static string ValidateExplicit(string? slug, string fieldName)
        {
            var normalized = Normalize(slug);

            if (normalized.Length == 0)
                throw new BusinessException($"{fieldName}不能为空", ErrorCodes.InvalidArgument);

            if (normalized.Length > MaxLength)
                throw new BusinessException($"{fieldName}长度不能超过 {MaxLength}", ErrorCodes.InvalidArgument);

            if (!Pattern.IsMatch(normalized))
                throw new BusinessException(
                    $"{fieldName}只能包含小写字母、数字与中划线（如 my-post）", ErrorCodes.InvalidArgument);

            return normalized;
        }

        /// <summary>确定性 fallback：<c>{prefix}-{Id 前 12 位十六进制}</c></summary>
        public static string Fallback(string prefix, Guid id) => $"{prefix}-{id:N}"[..(prefix.Length + 1 + 12)];

        /// <summary>
        /// fallback 形态的精确正则（与 <see cref="IsFallback"/> 等价，供数据库端筛选使用）：
        /// 归一化后为 <c>^{prefix}-[0-9a-f]{12}(-[0-9]+)?$</c>。
        ///
        /// <para>EF 查询中由 Npgsql 翻译为 PostgreSQL 的 <c>~</c> 正则匹配，避免用
        /// <c>LIKE 'post-%'</c> 误伤人工设置的 slug（如 <c>post-guide</c>）。</para>
        /// </summary>
        public static string FallbackRegexPattern(string prefix) =>
            $"^{Regex.Escape(prefix)}-[0-9a-f]{{12}}(-[0-9]+)?$";

        /// <summary>
        /// 判断 slug 是否仍是 fallback 形态（如 <c>post-0123456789ab</c>，也兼容自动去重产生的
        /// <c>-2</c> 等后缀）。回填接口只替换这种占位 slug，不动人工设置过的 slug。
        /// </summary>
        public static bool IsFallback(string? slug, string prefix)
        {
            var normalized = Normalize(slug);
            var head = prefix + "-";
            if (!normalized.StartsWith(head, StringComparison.Ordinal)) return false;

            var rest = normalized[head.Length..];
            if (rest.Length < 12) return false;

            for (var i = 0; i < 12; i++)
            {
                var c = rest[i];
                if (!(c is >= '0' and <= '9' or >= 'a' and <= 'f')) return false;
            }

            // 12 位 hex 之后只能是空或 "-数字"（唯一化后缀）
            if (rest.Length == 12) return true;
            if (rest[12] != '-') return false;
            if (rest.Length == 13) return false;
            for (var i = 13; i < rest.Length; i++)
            {
                if (rest[i] is not (>= '0' and <= '9')) return false;
            }
            return true;
        }

        /// <summary>
        /// 自动生成的 slug 冲突时依次尝试 base、base-2、base-3…（最多 1000 次）。
        /// 显式传入的 slug 冲突不走上这里——那种情况直接返回 4003，由调用方决定。
        /// </summary>
        public static async Task<string> EnsureUniqueAsync(
            string baseSlug,
            Func<string, Task<bool>> exists,
            CancellationToken cancellationToken = default)
        {
            var normalized = Normalize(baseSlug);
            if (!IsValid(normalized))
                throw new BusinessException("自动生成的 slug 不符合规则", ErrorCodes.BusinessRule);

            if (!await exists(normalized)) return normalized;

            for (var suffixNumber = 2; suffixNumber <= 1000; suffixNumber++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var suffix = "-" + suffixNumber;
                var maxBaseLength = MaxLength - suffix.Length;
                var trimmed = normalized.Length <= maxBaseLength
                    ? normalized
                    : normalized[..maxBaseLength].TrimEnd('-');
                if (trimmed.Length == 0) trimmed = "slug";

                var candidate = trimmed + suffix;
                if (!await exists(candidate)) return candidate;
            }

            throw new BusinessException("无法生成唯一的 slug，请稍后重试", ErrorCodes.BusinessRule);
        }

        /// <summary>
        /// 清洗 DeepSeek 返回的原始文本为候选 slug。
        ///
        /// <para>模型偶尔会带代码围栏、引号、<c>slug:</c> 前缀或解释文字，这里做防御式提取：
        /// 取第一行有内容的候选，去掉围栏/引号/前缀，只保留 ASCII 字母数字并转小写，
        /// 其它字符折叠为单中划线；非法或为空时返回空串（由调用方按生成失败处理，回退 fallback）。</para>
        /// </summary>
        public static string CleanGenerated(string? raw, int maxLength = GeneratedMaxLength)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

            string? chosen = null;
            foreach (var rawLine in raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var line = rawLine.Trim();

                // 代码围栏行：``` 或 ```text
                if (line.StartsWith("```", StringComparison.Ordinal))
                {
                    var fenceRest = line.TrimStart('`').Trim();
                    // 单独的语言标记（如 text / slug / markdown）跳过
                    if (fenceRest.Length == 0 || fenceRest.All(c => char.IsAsciiLetter(c))) continue;
                    line = fenceRest;
                }

                line = line.Replace("`", string.Empty, StringComparison.Ordinal).Trim().Trim('"', '\'').Trim();
                if (line.Length == 0) continue;

                // 容忍 "slug: hello-world" / "Slug：hello-world" 这类前缀
                var colon = line.LastIndexOfAny([':', '：']);
                if (colon >= 0) line = line[(colon + 1)..].Trim();
                if (line.Length == 0) continue;

                if (line.Any(char.IsAsciiLetterOrDigit))
                {
                    chosen = line;
                    break;
                }
            }

            if (chosen is null) return string.Empty;

            var limit = Math.Clamp(maxLength, 1, MaxLength);
            var builder = new StringBuilder(Math.Min(chosen.Length, limit));
            var lastWasHyphen = true; // 同时用来跳过开头的中划线

            foreach (var ch in chosen.ToLowerInvariant())
            {
                if (ch is >= 'a' and <= 'z' or >= '0' and <= '9')
                {
                    if (builder.Length >= limit) break;
                    builder.Append(ch);
                    lastWasHyphen = false;
                }
                else if (!lastWasHyphen)
                {
                    if (builder.Length >= limit) break;
                    builder.Append('-');
                    lastWasHyphen = true;
                }
            }

            while (builder.Length > 0 && builder[^1] == '-')
                builder.Length--;

            var result = builder.ToString();
            return IsValid(result) ? result : string.Empty;
        }
    }
}
