using Blog.Application.Common;
using Blog.Application.Common.Exceptions;

namespace Blog.Application.Services.Seo
{
    /// <summary>
    /// 业务服务共用的 slug 解析策略，集中两条路径，避免 Post/Category/Tag 各写一套：
    /// <list type="number">
    ///   <item><b>显式传入</b>：校验（非法 4001）→ 冲突返回 4003（与专栏标识一致）；</item>
    ///   <item><b>自动生成</b>：调用 <see cref="ISlugGenerator"/>（DeepSeek），失败/未配置回退确定性
    ///         fallback，冲突自动追加 -2/-3…，保证不阻塞发布。</item>
    /// </list>
    /// </summary>
    public static class SlugResolver
    {
        /// <summary>显式 slug：校验格式并检查唯一性（排除 <paramref name="exists"/> 调用方自行处理）</summary>
        public static async Task<string> ResolveExplicitAsync(
            string requestedSlug,
            string fieldName,
            Func<string, Task<bool>> exists,
            CancellationToken cancellationToken = default)
        {
            var normalized = SlugRules.ValidateExplicit(requestedSlug, fieldName);

            if (await exists(normalized))
                throw new BusinessException($"{fieldName}「{normalized}」已被占用", ErrorCodes.DuplicateResource);

            return normalized;
        }

        /// <summary>
        /// 自动生成 slug：DeepSeek 成功用其结果，否则/非法回退 <c>{fallbackPrefix}-{id12}</c>；
        /// 最后按 <paramref name="exists"/> 自动唯一化（-2/-3…）。
        /// </summary>
        public static async Task<string> GenerateAsync(
            ISlugGenerator generator,
            SlugEntityKind kind,
            string sourceText,
            string fallbackPrefix,
            Guid entityId,
            Func<string, Task<bool>> exists,
            CancellationToken cancellationToken = default)
        {
            var result = await generator.GenerateAsync(kind, sourceText, cancellationToken);
            var candidate = result.Succeeded ? SlugRules.Normalize(result.Slug) : string.Empty;

            if (!SlugRules.IsValid(candidate))
                candidate = SlugRules.Fallback(fallbackPrefix, entityId);

            return await SlugRules.EnsureUniqueAsync(candidate, exists, cancellationToken);
        }
    }
}
