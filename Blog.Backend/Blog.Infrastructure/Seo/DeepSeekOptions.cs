namespace Blog.Infrastructure.Seo
{
    /// <summary>
    /// DeepSeek slug 生成配置（对应 appsettings 的 <c>DeepSeek</c> 节）。
    ///
    /// <para><b>密钥不入库</b>：<see cref="ApiKey"/> 只能来自环境变量
    /// <c>DeepSeek__ApiKey</c>（.env 的 <c>DEEPSEEK_API_KEY</c>）或 user-secrets；
    /// 仓库里的 appsettings 只放空占位与非敏感默认值。</para>
    ///
    /// <para>未配置 Key 时不发 HTTP 请求，调用方回退确定性 fallback，发布不被阻塞。</para>
    /// </summary>
    public sealed class DeepSeekOptions
    {
        public const string SectionName = "DeepSeek";

        /// <summary>默认 API 基地址（DeepSeek 官方 OpenAI 兼容接口）</summary>
        public const string DefaultBaseUrl = "https://api.deepseek.com";

        /// <summary>默认模型</summary>
        public const string DefaultModel = "deepseek-chat";

        /// <summary>API Key。空 = 未配置（走 fallback；回填接口明确报错）</summary>
        public string ApiKey { get; set; } = string.Empty;

        /// <summary>API 基地址，默认 <see cref="DefaultBaseUrl"/>；请求路径为 {BaseUrl}/chat/completions</summary>
        public string BaseUrl { get; set; } = DefaultBaseUrl;

        /// <summary>模型名，默认 <see cref="DefaultModel"/></summary>
        public string Model { get; set; } = DefaultModel;

        /// <summary>单次请求超时秒数（1~60，默认 10）</summary>
        public int TimeoutSeconds { get; set; } = 10;

        /// <summary>失败后的最大重试次数（0~3，默认 1；仅对超时/网络错误/429/5xx 重试）</summary>
        public int MaxRetries { get; set; } = 1;
    }
}
