using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Blog.Application.Common;
using Blog.Application.Services.Seo;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Blog.Infrastructure.Seo
{
    /// <summary>
    /// DeepSeek slug 生成实现（OpenAI 兼容的 <c>/chat/completions</c> 接口）。
    ///
    /// <para><b>边界与防御</b></para>
    /// <list type="bullet">
    ///   <item>通过 <see cref="IHttpClientFactory"/> 创建命名客户端，避免长连接/DNS 常见坑；</item>
    ///   <item>单次请求有超时（<see cref="DeepSeekOptions.TimeoutSeconds"/>），失败按
    ///         <see cref="DeepSeekOptions.MaxRetries"/> 有限重试；仅超时/网络错误/429/5xx 重试，
    ///         4xx（如 401 Key 无效）立即失败；</item>
    ///   <item>请求体/响应体都按 JSON 防御式处理：响应缺字段、非 JSON、输出清洗后非法 → 失败结果；</item>
    ///   <item>日志只记脱敏原因（HTTP 状态码 / 是否超时 / 是否未配置），
    ///         **绝不记录 API Key、标题全文或请求体**。</item>
    /// </list>
    /// </summary>
    public sealed class DeepSeekSlugGenerator : ISlugGenerator
    {
        /// <summary>HttpClientFactory 命名客户端名（测试用它替换 primary handler）</summary>
        public const string HttpClientName = "deepseek";

        private const int MaxSourceTextLength = 500;

        private const string SystemPrompt =
            "You generate concise English URL slugs from blog article titles, category names or tag names (often Chinese). " +
            "Reply with ONLY the slug: lowercase ASCII letters, digits and single hyphens; 2 to 8 words; " +
            "at most 80 characters; no quotes, no backticks, no leading or trailing hyphen, no explanation.";

        /// <summary>
        /// 请求体序列化选项：不把中文标题转成 \uXXXX（保持请求体可读、减小 token 膨胀）。
        /// 这只是发往 DeepSeek 的 JSON 请求体，不是日志或 HTML 输出。
        /// </summary>
        private static readonly JsonSerializerOptions RequestJsonOptions = new()
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly DeepSeekOptions _options;
        private readonly ILogger<DeepSeekSlugGenerator> _logger;

        public DeepSeekSlugGenerator(
            IHttpClientFactory httpClientFactory,
            IOptions<DeepSeekOptions> options,
            ILogger<DeepSeekSlugGenerator> logger)
        {
            _httpClientFactory = httpClientFactory;
            _options = options.Value;
            _logger = logger;
        }

        public bool IsConfigured =>
            !string.IsNullOrWhiteSpace(_options.ApiKey) && TryBuildEndpoint(out _);

        public async Task<SlugGenerationResult> GenerateAsync(
            SlugEntityKind kind,
            string sourceText,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sourceText))
                return SlugGenerationResult.RequestFailed("缺少用于生成 slug 的文本");

            if (string.IsNullOrWhiteSpace(_options.ApiKey))
            {
                // 只记录「未配置」这一事实，不记录任何标题/密钥
                _logger.LogWarning("DeepSeek:ApiKey 未配置，slug 生成将使用确定性 fallback");
                return SlugGenerationResult.NotConfigured("未配置 DeepSeek:ApiKey");
            }

            if (!TryBuildEndpoint(out var endpoint))
            {
                _logger.LogWarning("DeepSeek:BaseUrl 配置非法，slug 生成将使用确定性 fallback");
                return SlugGenerationResult.NotConfigured("DeepSeek:BaseUrl 配置非法");
            }

            var model = string.IsNullOrWhiteSpace(_options.Model) ? DeepSeekOptions.DefaultModel : _options.Model.Trim();
            var sourceForPrompt = sourceText.Trim();
            if (sourceForPrompt.Length > MaxSourceTextLength)
                sourceForPrompt = sourceForPrompt[..MaxSourceTextLength];

            var userPrompt = kind switch
            {
                SlugEntityKind.Post => $"Article title: {sourceForPrompt}",
                SlugEntityKind.Category => $"Category name: {sourceForPrompt}",
                SlugEntityKind.Tag => $"Tag name: {sourceForPrompt}",
                _ => $"Title: {sourceForPrompt}",
            };

            var payload = JsonSerializer.Serialize(new
            {
                model,
                messages = new[]
                {
                    new { role = "system", content = SystemPrompt },
                    new { role = "user", content = userPrompt },
                },
                temperature = 0,
                max_tokens = 32,
                stream = false,
            }, RequestJsonOptions);

            var maxRetries = Math.Clamp(_options.MaxRetries, 0, 3);
            var timeout = TimeSpan.FromSeconds(Math.Clamp(_options.TimeoutSeconds, 1, 60));

            for (var attempt = 0; attempt <= maxRetries; attempt++)
            {
                var canRetry = attempt < maxRetries;

                try
                {
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeoutCts.CancelAfter(timeout);

                    using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey.Trim());
                    request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

                    var client = _httpClientFactory.CreateClient(HttpClientName);
                    using var response = await client.SendAsync(
                        request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);

                    if (response.IsSuccessStatusCode)
                    {
                        var body = await response.Content.ReadAsStringAsync(timeoutCts.Token);

                        string? content;
                        try
                        {
                            content = ExtractAssistantContent(body);
                        }
                        catch (JsonException)
                        {
                            _logger.LogWarning("DeepSeek 响应不是合法 JSON，slug 生成将使用确定性 fallback");
                            return SlugGenerationResult.InvalidResponse("响应不是合法 JSON");
                        }

                        if (string.IsNullOrWhiteSpace(content))
                        {
                            _logger.LogWarning("DeepSeek 响应缺少可用的 slug 内容，slug 生成将使用确定性 fallback");
                            return SlugGenerationResult.InvalidResponse("响应缺少 slug 内容");
                        }

                        var slug = SlugRules.CleanGenerated(content);
                        if (slug.Length == 0 || !SlugRules.IsValid(slug))
                        {
                            _logger.LogWarning("DeepSeek 返回的 slug 清洗后不合法，slug 生成将使用确定性 fallback");
                            return SlugGenerationResult.InvalidResponse("返回的 slug 不合法");
                        }

                        return SlugGenerationResult.Success(slug);
                    }

                    var status = (int)response.StatusCode;
                    if (IsTransientStatusCode(response.StatusCode) && canRetry)
                    {
                        _logger.LogWarning("DeepSeek 返回 HTTP {Status}，将重试第 {Attempt} 次", status, attempt + 1);
                        await DelayBeforeRetryAsync(attempt, cancellationToken);
                        continue;
                    }

                    _logger.LogWarning("DeepSeek 请求失败（HTTP {Status}），slug 生成将使用确定性 fallback", status);
                    return SlugGenerationResult.RequestFailed($"DeepSeek 返回 HTTP {status}");
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    if (canRetry)
                    {
                        _logger.LogWarning("DeepSeek 请求超时，将重试第 {Attempt} 次", attempt + 1);
                        await DelayBeforeRetryAsync(attempt, cancellationToken);
                        continue;
                    }

                    _logger.LogWarning("DeepSeek 请求超时，slug 生成将使用确定性 fallback");
                    return SlugGenerationResult.RequestFailed("DeepSeek 请求超时");
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException)
                {
                    if (canRetry)
                    {
                        _logger.LogWarning("DeepSeek 网络请求失败，将重试第 {Attempt} 次", attempt + 1);
                        await DelayBeforeRetryAsync(attempt, cancellationToken);
                        continue;
                    }

                    _logger.LogWarning("DeepSeek 网络请求失败，slug 生成将使用确定性 fallback");
                    return SlugGenerationResult.RequestFailed("DeepSeek 网络请求失败");
                }
            }

            return SlugGenerationResult.RequestFailed("DeepSeek 请求失败");
        }

        // ---------------------------------------------------------------- helpers

        private bool TryBuildEndpoint(out Uri endpoint)
        {
            endpoint = null!;

            var configured = string.IsNullOrWhiteSpace(_options.BaseUrl)
                ? DeepSeekOptions.DefaultBaseUrl
                : _options.BaseUrl.Trim();

            if (!Uri.TryCreate(configured, UriKind.Absolute, out var baseUri)
                || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
            {
                return false;
            }

            if (!Uri.TryCreate(baseUri.ToString().TrimEnd('/') + "/chat/completions", UriKind.Absolute, out var built))
                return false;

            endpoint = built;
            return true;
        }

        private static bool IsTransientStatusCode(HttpStatusCode statusCode) =>
            statusCode == HttpStatusCode.TooManyRequests || (int)statusCode >= 500;

        private static Task DelayBeforeRetryAsync(int attempt, CancellationToken cancellationToken) =>
            Task.Delay(TimeSpan.FromMilliseconds(200 * (attempt + 1)), cancellationToken);

        /// <summary>从 OpenAI 兼容响应中取 choices[0].message.content；任何缺字段都返回 null</summary>
        private static string? ExtractAssistantContent(string body)
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("choices", out var choices)
                || choices.ValueKind != JsonValueKind.Array
                || choices.GetArrayLength() == 0)
            {
                return null;
            }

            var first = choices[0];
            if (first.ValueKind != JsonValueKind.Object
                || !first.TryGetProperty("message", out var message)
                || message.ValueKind != JsonValueKind.Object
                || !message.TryGetProperty("content", out var content)
                || content.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            return content.GetString();
        }
    }
}
