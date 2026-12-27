using System.Net;
using Blog.Infrastructure.Seo;
using Blog.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.Tests.Integration;

/// <summary>
/// DeepSeek 成功路径（fake HTTP handler，绝不访问外网）与后台回填的隔离测试。
///
/// 每个用例都新建一个独立的测试库（<see cref="BlogApiFactory"/>），因此可以精确断言
/// 回填统计（剩余量、批大小）而不受共享测试库里其他用例的数据影响。
/// </summary>
[Collection(BlogApiCollection.Name)]
public sealed class SeoBackfillTests
{
    // ------------------------------------------------------------------ 自动生成 / fallback

    [Fact]
    public async Task DeepSeek_自动生成slug_冲突加后缀_失败回退fallback()
    {
        var mode = "success";
        using var host = new IsolatedSeoHost(_ => mode == "success"
            ? StubHttpMessageHandler.JsonContent("generated-slug")
            : new HttpResponseMessage(HttpStatusCode.InternalServerError));

        var admin = await host.Api.LoginAsync("admin@example.com", "Admin@12345");

        // 成功：标题 → DeepSeek 生成（请求确实进了 fake handler，没有外网调用）
        var p1 = await SeoTestSupport.CreatePostAsync(host.Api, admin, slug: null, title: "如何学习 C#");
        Assert.Equal("generated-slug", p1.Slug);

        var request = Assert.Single(host.Handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://deepseek.test/chat/completions", request.Uri!.ToString());
        Assert.Equal("Bearer sk-test-secret", request.Authorization);
        Assert.Contains("deepseek-chat", request.Body);
        Assert.Contains("如何学习 C#", request.Body);
        Assert.Contains("Article title:", request.Body);

        // 同一实体域内冲突 → 自动追加 -2，不阻塞发布
        var p2 = await SeoTestSupport.CreatePostAsync(host.Api, admin, slug: null, title: "另一篇同 slug 的文章");
        Assert.Equal("generated-slug-2", p2.Slug);

        // 分类/标签各自独立的唯一域
        var category = await SeoTestSupport.CreateCategoryAsync(host.Api, admin, name: "技术分类");
        Assert.Equal("generated-slug", category.Slug);
        var tag = await SeoTestSupport.CreateTagAsync(host.Api, admin, name: "CSharp");
        Assert.Equal("generated-slug", tag.Slug);

        // 失败：DeepSeek 500 → 不阻塞发布，回退确定性 fallback（post/category/tag-{Id前12位hex}）
        mode = "fail";
        var p3 = await SeoTestSupport.CreatePostAsync(host.Api, admin, slug: null, title: "失败回退的文章");
        Assert.Equal($"post-{p3.Id:N}"[..17], p3.Slug);
        Assert.Matches("^post-[0-9a-f]{12}$", p3.Slug);

        var category2 = await SeoTestSupport.CreateCategoryAsync(host.Api, admin, name: "失败分类");
        Assert.Equal($"category-{category2.Id:N}"[..21], category2.Slug);

        var tag2 = await SeoTestSupport.CreateTagAsync(host.Api, admin, name: "失败标签");
        Assert.Equal($"tag-{tag2.Id:N}"[..16], tag2.Slug);
    }

    // ------------------------------------------------------------------ 回填行为

    [Fact]
    public async Task 后台回填_仅替换fallback_分批与剩余量_自动唯一_失败不落库()
    {
        var mode = "fail";
        using var host = new IsolatedSeoHost(_ => mode == "success"
            ? StubHttpMessageHandler.JsonContent("backfilled-slug")
            : new HttpResponseMessage(HttpStatusCode.InternalServerError));

        var admin = await host.Api.LoginAsync("admin@example.com", "Admin@12345");

        // 人工设置的 slug 不应被回填改动
        var manual = await SeoTestSupport.CreatePostAsync(host.Api, admin, slug: "manual-slug");
        //  Handler 失败 → 三个实体都拿到确定性 fallback
        var postA = await SeoTestSupport.CreatePostAsync(host.Api, admin, slug: null, title: "回填文章 A");
        var postB = await SeoTestSupport.CreatePostAsync(host.Api, admin, slug: null, title: "回填文章 B");
        var category = await SeoTestSupport.CreateCategoryAsync(host.Api, admin, name: "回填分类");
        var tag = await SeoTestSupport.CreateTagAsync(host.Api, admin, name: "回填标签");

        Assert.Matches("^post-[0-9a-f]{12}$", postA.Slug);
        Assert.Matches("^post-[0-9a-f]{12}$", postB.Slug);
        Assert.Matches("^category-[0-9a-f]{12}$", category.Slug);
        Assert.Matches("^tag-[0-9a-f]{12}$", tag.Slug);

        mode = "success";
        var callsBefore = host.Handler.Requests.Count;

        // 第一批：limit=1 → 每类最多 1 条；文章剩 1 条，分类/标签已清空
        var (status1, code1, data1, msg1) = await host.Api.CallAsync<SeoBackfillResult>(
            HttpMethod.Post, "/api/admin/seo/backfill-slugs?limit=1", admin);
        Assert.True(status1 == HttpStatusCode.OK && code1 == Codes.Ok && data1 is not null,
            $"回填失败 {status1}/{code1} {msg1}");
        Assert.Equal(1, data1!.PostsUpdated);
        Assert.Equal(1, data1.CategoriesUpdated);
        Assert.Equal(1, data1.TagsUpdated);
        Assert.Equal(3, data1.TotalUpdated);
        Assert.Equal(1, data1.PostsRemaining);
        Assert.Equal(0, data1.CategoriesRemaining);
        Assert.Equal(0, data1.TagsRemaining);
        Assert.Equal(1, data1.TotalRemaining);
        Assert.Equal(1, data1.Limit);
        Assert.Equal(callsBefore + 3, host.Handler.Requests.Count);

        // 第二批：处理剩余文章；自动唯一化 → backfilled-slug / backfilled-slug-2
        var (status2, code2, data2, msg2) = await host.Api.CallAsync<SeoBackfillResult>(
            HttpMethod.Post, "/api/admin/seo/backfill-slugs?limit=50", admin);
        Assert.True(status2 == HttpStatusCode.OK && code2 == Codes.Ok && data2 is not null,
            $"回填失败 {status2}/{code2} {msg2}");
        Assert.Equal(1, data2!.PostsUpdated);
        Assert.Equal(0, data2.CategoriesUpdated);
        Assert.Equal(0, data2.TagsUpdated);
        Assert.Equal(1, data2.TotalUpdated);
        Assert.Equal(0, data2.PostsRemaining);
        Assert.Equal(0, data2.TotalRemaining);
        Assert.Equal(callsBefore + 4, host.Handler.Requests.Count);

        // 新 slug 可访问，序号保持稳定
        var first = await host.Api.CallAsync<SeoPostDetail>(HttpMethod.Get, "/api/posts/by-slug/backfilled-slug");
        Assert.Equal(HttpStatusCode.OK, first.Status);
        Assert.Equal("回填文章 A", first.Data!.Title);

        var second = await host.Api.CallAsync<SeoPostDetail>(HttpMethod.Get, "/api/posts/by-slug/backfilled-slug-2");
        Assert.Equal(HttpStatusCode.OK, second.Status);
        Assert.Equal("回填文章 B", second.Data!.Title);

        // 人工 slug 未被动过
        var manualLookup = await host.Api.CallAsync<SeoPostDetail>(HttpMethod.Get, "/api/posts/by-slug/manual-slug");
        Assert.Equal(HttpStatusCode.OK, manualLookup.Status);
        Assert.Equal(manual.Id, manualLookup.Data!.Id);

        // 分类/标签也各拿到 backfilled-slug（不同表的唯一域）
        var categoryLookup = await host.Api.CallAsync<SeoCategory>(
            HttpMethod.Get, "/api/categories/by-slug/backfilled-slug");
        Assert.Equal(HttpStatusCode.OK, categoryLookup.Status);
        Assert.Equal(category.Id, categoryLookup.Data!.Id);

        var tagLookup = await host.Api.CallAsync<SeoTag>(HttpMethod.Get, "/api/tags/by-slug/backfilled-slug");
        Assert.Equal(HttpStatusCode.OK, tagLookup.Status);
        Assert.Equal(tag.Id, tagLookup.Data!.Id);

        // 再次调用：没有 fallback 可处理 → 0 更新、0 剩余、不再调用 DeepSeek
        var callsBeforeNoop = host.Handler.Requests.Count;
        var (status3, code3, data3, _) = await host.Api.CallAsync<SeoBackfillResult>(
            HttpMethod.Post, "/api/admin/seo/backfill-slugs?limit=50", admin);
        Assert.True(status3 == HttpStatusCode.OK && code3 == Codes.Ok && data3 is not null);
        Assert.Equal(0, data3!.TotalUpdated);
        Assert.Equal(0, data3.TotalRemaining);
        Assert.Equal(callsBeforeNoop, host.Handler.Requests.Count);

        // 失败场景：DeepSeek 请求失败 → 明确错误（4002），且本次不落库（fallback slug 保持不变）
        mode = "fail";
        var postC = await SeoTestSupport.CreatePostAsync(host.Api, admin, slug: null, title: "失败回填文章 C");
        Assert.Matches("^post-[0-9a-f]{12}$", postC.Slug);

        var callsBeforeFailure = host.Handler.Requests.Count;
        var failure = await host.Api.CallAsync<SeoBackfillResult>(
            HttpMethod.Post, "/api/admin/seo/backfill-slugs?limit=50", admin);
        Assert.Equal(HttpStatusCode.BadRequest, failure.Status);
        Assert.Equal(Codes.BusinessRule, failure.Code);
        Assert.Contains("DeepSeek", failure.Message);
        Assert.Null(failure.Data);
        Assert.Equal(callsBeforeFailure + 1, host.Handler.Requests.Count);

        var unchanged = await host.Api.CallAsync<SeoPostDetail>(
            HttpMethod.Get, $"/api/posts/by-slug/{postC.Slug}");
        Assert.Equal(HttpStatusCode.OK, unchanged.Status);
        Assert.Equal(postC.Id, unchanged.Data!.Id);
    }

    // ------------------------------------------------------------------ 独立测试宿主

    /// <summary>
    /// 隔离宿主：独立测试库 + 指向 fake handler 的 DeepSeek 配置。
    /// 所有 DeepSeek 请求都被 <see cref="StubHttpMessageHandler"/> 截获，不会访问外网。
    /// </summary>
    private sealed class IsolatedSeoHost : IDisposable
    {
        private readonly BlogApiFactory _databaseFactory;
        private readonly Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> _factory;

        public StubHttpMessageHandler Handler { get; }
        public ApiClient Api { get; }

        public IsolatedSeoHost(Func<CapturedHttpRequest, HttpResponseMessage> responder)
        {
            Handler = new StubHttpMessageHandler(responder);
            _databaseFactory = new BlogApiFactory();

            _factory = _databaseFactory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["DeepSeek:ApiKey"] = "sk-test-secret",
                        ["DeepSeek:BaseUrl"] = "https://deepseek.test",
                        ["DeepSeek:Model"] = "deepseek-chat",
                        ["DeepSeek:TimeoutSeconds"] = "5",
                        ["DeepSeek:MaxRetries"] = "0",
                        ["Site:PublicBaseUrl"] = "http://localhost:8080",
                    }));

                builder.ConfigureServices(services =>
                {
                    services.AddHttpClient(DeepSeekSlugGenerator.HttpClientName)
                        .ConfigurePrimaryHttpMessageHandler(() => Handler);
                });
            });

            Api = new ApiClient(_factory.CreateClient());
        }

        public void Dispose()
        {
            _factory.Dispose();
            var adminBuilder = new Npgsql.NpgsqlConnectionStringBuilder(
                BlogApiFactory.ResolveConnectionString())
            { Database = "postgres" };

            Npgsql.NpgsqlConnection.ClearAllPools();
            using var connection = new Npgsql.NpgsqlConnection(adminBuilder.ConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"DROP DATABASE IF EXISTS \"{_databaseFactory.TestDatabaseName}\" WITH (FORCE)";
            command.ExecuteNonQuery();

            _databaseFactory.Dispose();
        }
    }
}
