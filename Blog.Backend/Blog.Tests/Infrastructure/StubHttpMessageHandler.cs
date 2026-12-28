using System.Net;
using System.Text;
using System.Text.Json;

namespace Blog.Tests.Infrastructure;

/// <summary>被 fake handler 捕获的请求快照（请求对象在发送后会被释放，必须拷贝出来）</summary>
public sealed record CapturedHttpRequest(HttpMethod Method, Uri? Uri, string? Authorization, string? Body);

/// <summary>
/// 测试用 HttpMessageHandler：记录每次请求并按回调返回响应，**不会访问外网**。
/// 用于 DeepSeek slug 生成与回填接口的测试（要求：测试禁止真实调用外网）。
/// </summary>
public sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<CapturedHttpRequest, CancellationToken, Task<HttpResponseMessage>> _responder;

    public StubHttpMessageHandler(Func<CapturedHttpRequest, HttpResponseMessage> responder)
        : this((request, _) => Task.FromResult(responder(request)))
    {
    }

    public StubHttpMessageHandler(Func<CapturedHttpRequest, CancellationToken, Task<HttpResponseMessage>> responder)
    {
        _responder = responder;
    }

    public List<CapturedHttpRequest> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null
            ? null
            : await request.Content.ReadAsStringAsync(cancellationToken);
        var captured = new CapturedHttpRequest(
            request.Method,
            request.RequestUri,
            request.Headers.Authorization?.ToString(),
            body);

        lock (Requests)
        {
            Requests.Add(captured);
        }

        return await _responder(captured, cancellationToken);
    }

    /// <summary>构造一个 OpenAI 兼容的成功响应（choices[0].message.content = content）</summary>
    public static HttpResponseMessage JsonContent(string content) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new
                {
                    choices = new[]
                    {
                        new { message = new { role = "assistant", content } },
                    },
                }),
                Encoding.UTF8,
                "application/json"),
        };
}

/// <summary>返回固定 handler 的 IHttpClientFactory（单元测试里替换 DI 的命名客户端）</summary>
public sealed class StubHttpClientFactory : IHttpClientFactory
{
    private readonly HttpClient _client;

    public StubHttpClientFactory(HttpMessageHandler handler)
    {
        _client = new HttpClient(handler, disposeHandler: false);
    }

    public HttpClient CreateClient(string name) => _client;
}
