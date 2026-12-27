using System.Net;
using System.Text;
using Blog.Application.Services.Seo;
using Blog.Infrastructure.Seo;
using Blog.Tests.Infrastructure;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Blog.Tests.Unit;

/// <summary>
/// DeepSeek slug 生成的单元测试：全部使用 fake HTTP handler，**绝不访问外网**。
/// 覆盖：请求格式、输出清洗、未配置/HTTP 失败/超时/非法响应、有限重试、日志脱敏
/// （不记录 API Key 与标题全文）。
/// </summary>
public sealed class DeepSeekSlugGeneratorTests
{
    private const string TestKey = "sk-test-secret-do-not-log";
    private const string TestTitle = "如何用 EF Core 做数据库优化与全文检索";

    private static DeepSeekOptions Options(bool withKey = true, int maxRetries = 0, int timeoutSeconds = 5) => new()
    {
        ApiKey = withKey ? TestKey : string.Empty,
        BaseUrl = "https://deepseek.test",
        Model = "deepseek-chat",
        MaxRetries = maxRetries,
        TimeoutSeconds = timeoutSeconds,
    };

    private static (DeepSeekSlugGenerator Generator, CapturingLogger<DeepSeekSlugGenerator> Logger) Create(
        StubHttpMessageHandler handler, DeepSeekOptions? options = null)
    {
        var logger = new CapturingLogger<DeepSeekSlugGenerator>();
        var generator = new DeepSeekSlugGenerator(
            new StubHttpClientFactory(handler),
            Microsoft.Extensions.Options.Options.Create(options ?? Options()),
            logger);
        return (generator, logger);
    }

    // ------------------------------------------------------------------ 成功路径

    [Fact]
    public async Task 成功_请求格式正确_输出被清洗为kebab_case()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.JsonContent("  How to Learn C#!  "));
        var (generator, _) = Create(handler);

        var result = await generator.GenerateAsync(SlugEntityKind.Post, TestTitle);

        Assert.True(result.Succeeded, $"应成功，实际 {result.Failure} / {result.Error}");
        Assert.Equal("how-to-learn-c", result.Slug);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://deepseek.test/chat/completions", request.Uri!.ToString());
        Assert.Equal($"Bearer {TestKey}", request.Authorization);
        Assert.Contains("\"model\":\"deepseek-chat\"", request.Body);
        // 发送给 DeepSeek 的标题必须是完整原文（不是日志，不应脱敏）
        Assert.Contains(TestTitle, request.Body);
        Assert.Contains("Article title:", request.Body);
    }

    [Theory]
    [InlineData("```\nHow to Learn C#\n```", "how-to-learn-c")]
    [InlineData("```text\nmy-slug\n```", "my-slug")]
    [InlineData("slug: my-cool-post", "my-cool-post")]
    [InlineData("\"quoted-slug\"", "quoted-slug")]
    [InlineData("  Multiple   spaces_here  ", "multiple-spaces-here")]
    public async Task 成功_模型输出带围栏或前缀时被清洗(string raw, string expected)
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.JsonContent(raw));
        var (generator, _) = Create(handler);

        var result = await generator.GenerateAsync(SlugEntityKind.Post, TestTitle);

        Assert.True(result.Succeeded, $"{raw} 应被清洗为合法 slug，实际 {result.Failure}");
        Assert.Equal(expected, result.Slug);
    }

    // ------------------------------------------------------------------ 未配置

    [Fact]
    public async Task 未配置Key_不发起HTTP请求_返回NotConfigured并记录脱敏Warning()
    {
        var handler = new StubHttpMessageHandler(_ => throw new InvalidOperationException("不应发起网络请求"));
        var (generator, logger) = Create(handler, Options(withKey: false));

        Assert.False(generator.IsConfigured);

        var result = await generator.GenerateAsync(SlugEntityKind.Post, TestTitle);

        Assert.False(result.Succeeded);
        Assert.Equal(SlugGenerationFailure.NotConfigured, result.Failure);
        Assert.Empty(handler.Requests);
        Assert.Contains(logger.Messages, m => m.Contains("未配置", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Messages, m => m.Contains(TestTitle, StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Messages, m => m.Contains(TestKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task BaseUrl非法_按未配置处理且不发请求()
    {
        var handler = new StubHttpMessageHandler(_ => throw new InvalidOperationException("不应发起网络请求"));
        var options = Options();
        options.BaseUrl = "not-a-valid-url";
        var (generator, _) = Create(handler, options);

        Assert.False(generator.IsConfigured);
        var result = await generator.GenerateAsync(SlugEntityKind.Post, TestTitle);

        Assert.Equal(SlugGenerationFailure.NotConfigured, result.Failure);
        Assert.Empty(handler.Requests);
    }

    // ------------------------------------------------------------------ HTTP 失败与重试

    [Fact]
    public async Task HTTP500_按MaxRetries有限重试后返回RequestFailed()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var (generator, logger) = Create(handler, Options(maxRetries: 1));

        var result = await generator.GenerateAsync(SlugEntityKind.Post, TestTitle);

        Assert.Equal(SlugGenerationFailure.RequestFailed, result.Failure);
        Assert.Contains("500", result.Error);
        Assert.Equal(2, handler.Requests.Count);
        Assert.DoesNotContain(logger.Messages, m => m.Contains(TestKey, StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Messages, m => m.Contains(TestTitle, StringComparison.Ordinal));
    }

    [Fact]
    public async Task HTTP500一次后成功_按重试次数恢复()
    {
        var attempt = 0;
        var handler = new StubHttpMessageHandler(_ =>
            ++attempt == 1
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : StubHttpMessageHandler.JsonContent("recovered-slug"));
        var (generator, _) = Create(handler, Options(maxRetries: 1));

        var result = await generator.GenerateAsync(SlugEntityKind.Post, TestTitle);

        Assert.True(result.Succeeded);
        Assert.Equal("recovered-slug", result.Slug);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task HTTP401_鉴权失败_不重试()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var (generator, _) = Create(handler, Options(maxRetries: 3));

        var result = await generator.GenerateAsync(SlugEntityKind.Post, TestTitle);

        Assert.Equal(SlugGenerationFailure.RequestFailed, result.Failure);
        Assert.Contains("401", result.Error);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task 超时_按失败处理且重试次数受限()
    {
        var handler = new StubHttpMessageHandler(async (_, cancellationToken) =>
        {
            // 模拟慢响应：一直等待直到请求被超时取消
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return StubHttpMessageHandler.JsonContent("too-late");
        });
        var (generator, _) = Create(handler, Options(maxRetries: 0, timeoutSeconds: 1));

        var result = await generator.GenerateAsync(SlugEntityKind.Post, TestTitle);

        Assert.Equal(SlugGenerationFailure.RequestFailed, result.Failure);
        Assert.Contains("超时", result.Error);
        Assert.Single(handler.Requests);
    }

    // ------------------------------------------------------------------ 响应解析防御

    [Theory]
    [InlineData("not-json")]
    [InlineData("{}")]
    [InlineData("{\"choices\":[]}")]
    [InlineData("{\"choices\":[{\"message\":{}}]}")]
    [InlineData("{\"choices\":[{\"message\":{\"content\":123}}]}")]
    public async Task 响应缺字段或非JSON_返回InvalidResponse(string body)
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        });
        var (generator, logger) = Create(handler, Options(maxRetries: 1));

        var result = await generator.GenerateAsync(SlugEntityKind.Post, TestTitle);

        Assert.Equal(SlugGenerationFailure.InvalidResponse, result.Failure);
        // 响应格式错误不是网络错误：不做无意义重试
        Assert.Single(handler.Requests);
        Assert.DoesNotContain(logger.Messages, m => m.Contains(TestKey, StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Messages, m => m.Contains(TestTitle, StringComparison.Ordinal));
    }

    [Fact]
    public async Task 模型只返回中文_清洗后为空_按InvalidResponse处理()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.JsonContent("纯中文标题没有英文"));
        var (generator, _) = Create(handler);

        var result = await generator.GenerateAsync(SlugEntityKind.Post, TestTitle);

        Assert.Equal(SlugGenerationFailure.InvalidResponse, result.Failure);
        Assert.Null(result.Slug);
    }

    // ------------------------------------------------------------------ 辅助

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }
    }
}
