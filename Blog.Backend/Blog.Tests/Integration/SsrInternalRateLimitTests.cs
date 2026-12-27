using System.Net;
using Blog.Application.Interfaces;
using Blog.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.Tests.Integration;

/// <summary>
/// B11 端点级验证：在真实中间件管道里开启限流后，
///   - 不带令牌的公开只读请求会被限流（429）；
///   - 带正确 X-SSR-Internal-Token 的公开 GET 不受限流（即使桶已空）；
///   - 错误令牌仍受限流；
///   - 带正确令牌的后台 GET 仍受限流（令牌只豁免公开只读接口）。
/// 测试夹具默认关闭限流；这里用 WithWebHostBuilder 单独开启并只留容量 1 的 default 规则。
/// </summary>
[Collection(BlogApiCollection.Name)]
public sealed class SsrInternalRateLimitTests
{
    private const string Token = "integration-ssr-internal-token-0123456789abcdef";

    private readonly BlogApiFixture _fixture;

    public SsrInternalRateLimitTests(BlogApiFixture fixture)
    {
        _fixture = fixture;
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string path, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null)
            request.Headers.TryAddWithoutValidation(SsrOptions.InternalTokenHeaderName, token);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task 正确令牌的公开只读GET免除限流_无令牌与错误令牌仍受限()
    {
        using var factory = _fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["RateLimit:Enabled"] = "true",
                    ["Ssr:InternalToken"] = Token,
                }));

            builder.ConfigureTestServices(services =>
            {
                services.PostConfigure<RateLimitOptions>(options =>
                {
                    options.Enabled = true;
                    options.FallbackToMemory = true;
                    var rule = options.Rules.Single(r => r.Name == "default");
                    rule.Capacity = 1;
                    rule.TokensPerSecond = 1;
                });
            });
        });
        using var client = factory.CreateClient();

        // 1) 无令牌：容量 1，连续请求必然出现 429
        var withoutToken = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
            withoutToken.Add((await GetAsync(client, "/api/site/config", null)).StatusCode);
        Assert.Contains(HttpStatusCode.TooManyRequests, withoutToken);

        // 2) 错误令牌：仍不豁免（桶已被打空，连续请求应出现 429）
        var wrongToken = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
            wrongToken.Add((await GetAsync(client, "/api/site/config", "wrong-token")).StatusCode);
        Assert.Contains(HttpStatusCode.TooManyRequests, wrongToken);

        // 3) 正确令牌：公开 GET 免除限流，即使桶已空也都成功
        for (var i = 0; i < 10; i++)
        {
            var response = await GetAsync(client, "/api/site/config", Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        // 4) 正确令牌 + 后台 GET：仍走正常限流（不等到授权，先被限流挡住）
        var adminWithToken = new List<HttpStatusCode>();
        for (var i = 0; i < 6; i++)
            adminWithToken.Add((await GetAsync(client, "/api/admin/analytics/overview", Token)).StatusCode);
        Assert.Contains(HttpStatusCode.TooManyRequests, adminWithToken);
    }
}
