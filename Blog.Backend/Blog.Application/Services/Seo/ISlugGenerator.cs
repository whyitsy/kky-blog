namespace Blog.Application.Services.Seo
{
    /// <summary>需要生成 slug 的实体类型（用于给 DeepSeek 的提示词与日志脱敏分类）</summary>
    public enum SlugEntityKind
    {
        Post,
        Category,
        Tag,
    }

    /// <summary>slug 生成失败的原因（回填接口据此给出明确错误，不伪装成功）</summary>
    public enum SlugGenerationFailure
    {
        None,
        /// <summary>未配置 API Key / BaseUrl 非法</summary>
        NotConfigured,
        /// <summary>HTTP 失败/超时/网络错误（已按上限重试）</summary>
        RequestFailed,
        /// <summary>响应无法解析或清洗后不是合法 slug</summary>
        InvalidResponse,
    }

    /// <summary>
    /// 一次 slug 生成的结果。<see cref="Error"/> 只含脱敏后的原因（如 HTTP 状态码），
    /// 不含 API Key、标题全文或请求体。
    /// </summary>
    public sealed record SlugGenerationResult(string? Slug, SlugGenerationFailure Failure, string? Error = null)
    {
        public bool Succeeded => Failure == SlugGenerationFailure.None && !string.IsNullOrEmpty(Slug);

        public static SlugGenerationResult Success(string slug) =>
            new(slug, SlugGenerationFailure.None);

        public static SlugGenerationResult NotConfigured(string error) =>
            new(null, SlugGenerationFailure.NotConfigured, error);

        public static SlugGenerationResult RequestFailed(string error) =>
            new(null, SlugGenerationFailure.RequestFailed, error);

        public static SlugGenerationResult InvalidResponse(string error) =>
            new(null, SlugGenerationFailure.InvalidResponse, error);
    }

    /// <summary>
    /// 标题/名称 → 短英文 kebab-case slug 的生成入口。
    ///
    /// <para>实现（<c>DeepSeekSlugGenerator</c>）负责调用 DeepSeek API、有限重试与输出清洗；
    /// 失败时返回 <see cref="SlugGenerationResult"/> 而不是抛异常，由调用方回退到确定性 fallback。
    /// 后台回填接口要求明确失败，因此额外暴露 <see cref="IsConfigured"/> 供预检。</para>
    /// </summary>
    public interface ISlugGenerator
    {
        /// <summary>是否已配置可用的 DeepSeek 凭据/地址（缺 Key 时不发起 HTTP 请求）</summary>
        bool IsConfigured { get; }

        /// <summary>
        /// 为目标文本生成 slug。失败返回带原因的结果（不抛业务异常）；
        /// 调用方取消时抛 <see cref="OperationCanceledException"/>。
        /// </summary>
        Task<SlugGenerationResult> GenerateAsync(
            SlugEntityKind kind,
            string sourceText,
            CancellationToken cancellationToken = default);
    }
}
