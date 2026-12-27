using System.Net;
using System.Xml.Linq;
using Blog.Application.Common;
using Blog.Application.Interfaces;
using Blog.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Blog.Tests.Integration;

/// <summary>
/// 站点级 SEO 配置与公开 SEO 端点（sitemap.xml / robots.txt / rss.xml）的集成测试。
/// 同时验证旧公开路径 /post/{guid} 不被新路由处理（不 301、不 200）。
/// </summary>
[Collection(BlogApiCollection.Name)]
public sealed class SeoPublicEndpointsTests
{
    private readonly BlogApiFixture _fixture;
    private readonly ApiClient _api;
    private string? _adminToken;

    public SeoPublicEndpointsTests(BlogApiFixture fixture)
    {
        _fixture = fixture;
        _api = new ApiClient(fixture.CreateClient());
    }

    private async Task<string> AdminAsync() =>
        _adminToken ??= await _api.LoginAsync("admin@example.com", "Admin@12345");

    private string BaseUrl =>
        _fixture.Factory.Services.GetRequiredService<IOptions<SiteOptions>>().Value.BaseUrl;

    // ------------------------------------------------------------------ 站点配置

    [Fact]
    public async Task 站点配置_SEO字段_可读写且校验长度与OG图白名单()
    {
        var admin = await AdminAsync();

        // 站点描述：正常值（trim 后保存）
        var description = $"测试站点描述-{Guid.NewGuid():N}";
        var updated = await SeoTestSupport.PutSiteConfigAsync(_api, admin, "SiteDescription", $"  {description}  ");
        Assert.Equal(description, updated.SiteDescription);

        // 匿名读取也包含该字段
        var config = await SeoTestSupport.GetSiteConfigAsync(_api);
        Assert.Equal(description, config.SiteDescription);

        // 站点描述超 300 → 4001
        var longDesc = await _api.CallAsync<SeoSiteConfig>(
            HttpMethod.Put, "/api/site/config", admin,
            new
            {
                key = "SiteDescription",
                value = new string('中', FieldLimits.SiteDescription + 1),
                version = await SeoTestSupport.VersionOfConfigAsync(_api, "SiteDescription"),
            });
        Assert.Equal(HttpStatusCode.BadRequest, longDesc.Status);
        Assert.Equal(Codes.InvalidArgument, longDesc.Code);
        Assert.Contains("站点描述", longDesc.Message);

        // 默认分享图：外部地址被拒（MediaPath 白名单），本站地址放行
        var badOg = await _api.CallAsync<SeoSiteConfig>(
            HttpMethod.Put, "/api/site/config", admin,
            new
            {
                key = "SiteDefaultOgImage",
                value = SeoTestSupport.EvilMediaUrl,
                version = await SeoTestSupport.VersionOfConfigAsync(_api, "SiteDefaultOgImage"),
            });
        Assert.Equal(HttpStatusCode.BadRequest, badOg.Status);
        Assert.Equal(Codes.InvalidArgument, badOg.Code);
        Assert.Contains("OG", badOg.Message);

        var ogUrl = SeoTestSupport.GoodOgImageUrl;
        var updatedOg = await SeoTestSupport.PutSiteConfigAsync(_api, admin, "SiteDefaultOgImage", ogUrl);
        Assert.Equal(ogUrl, updatedOg.SiteDefaultOgImage);

        // 站长验证码三个字段：可写可读，超长被拒
        var google = $"google-{Guid.NewGuid():N}";
        var bing = $"bing-{Guid.NewGuid():N}";
        var baidu = $"baidu-{Guid.NewGuid():N}";

        var afterGoogle = await SeoTestSupport.PutSiteConfigAsync(
            _api, admin, "SiteVerificationGoogle", $"  {google}  ");
        Assert.Equal(google, afterGoogle.SiteVerificationGoogle);

        var afterBing = await SeoTestSupport.PutSiteConfigAsync(_api, admin, "SiteVerificationBing", bing);
        Assert.Equal(bing, afterBing.SiteVerificationBing);

        var afterBaidu = await SeoTestSupport.PutSiteConfigAsync(_api, admin, "SiteVerificationBaidu", baidu);
        Assert.Equal(baidu, afterBaidu.SiteVerificationBaidu);
        Assert.Equal(google, afterBaidu.SiteVerificationGoogle);

        var tooLongVerify = await _api.CallAsync<SeoSiteConfig>(
            HttpMethod.Put, "/api/site/config", admin,
            new
            {
                key = "SiteVerificationGoogle",
                value = new string('v', FieldLimits.SiteVerificationCode + 1),
                version = await SeoTestSupport.VersionOfConfigAsync(_api, "SiteVerificationGoogle"),
            });
        Assert.Equal(HttpStatusCode.BadRequest, tooLongVerify.Status);
        Assert.Equal(Codes.InvalidArgument, tooLongVerify.Code);
        Assert.Contains("Google", tooLongVerify.Message);

        var final = await SeoTestSupport.GetSiteConfigAsync(_api);
        Assert.Equal(ogUrl, final.SiteDefaultOgImage);
        Assert.Equal(google, final.SiteVerificationGoogle);
        Assert.Equal(bing, final.SiteVerificationBing);
        Assert.Equal(baidu, final.SiteVerificationBaidu);
    }

    // ------------------------------------------------------------------ sitemap / robots / rss

    [Fact]
    public async Task Sitemap_只含规范slugURL_排除草稿软删搜索与私有路径_内容变更后缓存失效()
    {
        var admin = await AdminAsync();

        var category = await SeoTestSupport.CreateCategoryAsync(
            _api, admin, slug: $"seo-cat-{Guid.NewGuid():N}");
        var tag = await SeoTestSupport.CreateTagAsync(
            _api, admin, slug: $"seo-tag-{Guid.NewGuid():N}");

        var publishedSlug = $"seo-published-{Guid.NewGuid():N}";
        var published = await SeoTestSupport.CreatePostAsync(
            _api, admin, publish: true, slug: publishedSlug,
            categoryId: category.Id, tagIds: [tag.Id]);
        var draftSlug = $"seo-draft-{Guid.NewGuid():N}";
        await SeoTestSupport.CreatePostAsync(_api, admin, publish: false, slug: draftSlug);
        var deletedSlug = $"seo-deleted-{Guid.NewGuid():N}";
        var toDelete = await SeoTestSupport.CreatePostAsync(_api, admin, publish: true, slug: deletedSlug);
        var delete = await _api.CallAsync<object>(
            HttpMethod.Delete, $"/api/posts/{toDelete.Id}?version={toDelete.Version}", admin);
        Assert.Equal(HttpStatusCode.OK, delete.Status);

        using var client = _fixture.CreateClient();
        var response = await client.GetAsync("/sitemap.xml");
        var xml = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/xml", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet);
        Assert.Contains("public", response.Headers.CacheControl?.ToString());
        Assert.Contains("max-age=600", response.Headers.CacheControl?.ToString());

        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var doc = XDocument.Parse(xml);
        var locs = doc.Root!.Descendants(ns + "loc").Select(e => e.Value).ToHashSet();
        var baseUrl = BaseUrl;

        Assert.Contains($"{baseUrl}/", locs);
        Assert.Contains($"{baseUrl}/posts", locs);
        Assert.Contains($"{baseUrl}/archive", locs);
        Assert.Contains($"{baseUrl}/collections", locs);
        Assert.Contains($"{baseUrl}/collections/sample-collection", locs);
        Assert.Contains($"{baseUrl}/categories", locs);
        Assert.Contains($"{baseUrl}/tags", locs);
        Assert.Contains($"{baseUrl}/categories/{category.Slug}", locs);
        Assert.Contains($"{baseUrl}/tags/{tag.Slug}", locs);
        Assert.Contains($"{baseUrl}/post/{publishedSlug}", locs);

        // 草稿、软删、旧 GUID 地址、搜索与后台路径都不得出现
        Assert.DoesNotContain(locs, u => u.Contains(draftSlug));
        Assert.DoesNotContain(locs, u => u.Contains(deletedSlug));
        Assert.DoesNotContain(locs, u => u.Contains($"/post/{published.Id}", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(locs, u => u.Contains("/admin") || u.Contains("/login") || u.Contains("keyword="));
        Assert.DoesNotContain(locs, u => u.Contains("?page="));

        // 发布新文章后缓存应立即失效（服务层主动清除 SEO 缓存）
        var newerSlug = $"seo-newer-{Guid.NewGuid():N}";
        await SeoTestSupport.CreatePostAsync(_api, admin, publish: true, slug: newerSlug);

        var refreshed = await client.GetAsync("/sitemap.xml");
        var refreshedLocs = XDocument.Parse(await refreshed.Content.ReadAsStringAsync())
            .Root!.Descendants(ns + "loc").Select(e => e.Value).ToHashSet();
        Assert.Contains($"{baseUrl}/post/{newerSlug}", refreshedLocs);
    }

    [Fact]
    public async Task Robots_允许公开资源与媒体_屏蔽后台登录API_含Sitemap_不含外部平台信息()
    {
        using var client = _fixture.CreateClient();
        var response = await client.GetAsync("/robots.txt");
        var text = await response.Content.ReadAsStringAsync();
        var baseUrl = BaseUrl;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet);

        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Contains("User-agent: *", lines);
        Assert.Contains("Allow: /", lines);
        Assert.Contains("Allow: /assets/", lines);
        Assert.Contains("Disallow: /admin", lines);
        Assert.Contains("Disallow: /me", lines);
        Assert.Contains("Disallow: /login", lines);
        Assert.Contains("Disallow: /auth", lines);
        Assert.Contains("Disallow: /api", lines);
        Assert.Contains("Allow: /api/files/", lines);
        Assert.Contains($"Sitemap: {baseUrl}/sitemap.xml", lines);

        // 媒体精确 Allow 覆盖 /api 的 Disallow
        var disallowApi = Array.IndexOf(lines, "Disallow: /api");
        var allowFiles = Array.IndexOf(lines, "Allow: /api/files/");
        Assert.True(disallowApi >= 0 && allowFiles > disallowApi,
            "/api/files/ 的 Allow 应出现在 Disallow: /api 之后（更具体的规则）");

        // 不输出任何外部平台/自动数据信息
        var lower = text.ToLowerInvariant();
        Assert.DoesNotContain("google", lower);
        Assert.DoesNotContain("bing", lower);
        Assert.DoesNotContain("baidu", lower);
        Assert.DoesNotContain("yandex", lower);
        Assert.DoesNotContain("search console", lower);
    }

    [Fact]
    public async Task Rss_最近已发布文章_绝对URL_排除草稿软删_站点描述变更后缓存失效()
    {
        var admin = await AdminAsync();

        var publishedSlug = $"seo-rss-{Guid.NewGuid():N}";
        var published = await SeoTestSupport.CreatePostAsync(
            _api, admin, publish: true, slug: publishedSlug,
            title: $"RSS 测试文章-{Guid.NewGuid():N}");
        var draftSlug = $"seo-rss-draft-{Guid.NewGuid():N}";
        await SeoTestSupport.CreatePostAsync(_api, admin, publish: false, slug: draftSlug);
        var deletedSlug = $"seo-rss-deleted-{Guid.NewGuid():N}";
        var toDelete = await SeoTestSupport.CreatePostAsync(_api, admin, publish: true, slug: deletedSlug);
        await _api.CallAsync<object>(
            HttpMethod.Delete, $"/api/posts/{toDelete.Id}?version={toDelete.Version}", admin);

        // 先写一个唯一的站点描述，验证 RSS 使用它且站点配置变更会清 SEO 缓存
        var description = $"RSS 站点描述-{Guid.NewGuid():N}";
        await SeoTestSupport.PutSiteConfigAsync(_api, admin, "SiteDescription", description);

        using var client = _fixture.CreateClient();
        var response = await client.GetAsync("/rss.xml");
        var xml = await response.Content.ReadAsStringAsync();
        var baseUrl = BaseUrl;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/rss+xml", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet);

        var doc = XDocument.Parse(xml);
        var channel = doc.Root!.Element("channel")!;
        Assert.Equal(description, channel.Element("description")?.Value);

        var links = channel.Elements("item").Select(i => i.Element("link")?.Value).ToList();
        Assert.Contains($"{baseUrl}/post/{publishedSlug}", links);
        Assert.DoesNotContain(links, l => l is not null && l.Contains(draftSlug));
        Assert.DoesNotContain(links, l => l is not null && l.Contains(deletedSlug));
        Assert.All(links, l => Assert.StartsWith(baseUrl, l));

        // RSS 中对应 item 的标题/guid
        var item = channel.Elements("item").Single(i => i.Element("link")?.Value == $"{baseUrl}/post/{publishedSlug}");
        Assert.Equal(published.Title, item.Element("title")?.Value);
        Assert.Equal($"{baseUrl}/post/{publishedSlug}", item.Element("guid")?.Value);

        // 更新站点描述后，RSS 缓存失效并输出新描述
        var newDescription = $"RSS 新描述-{Guid.NewGuid():N}";
        await SeoTestSupport.PutSiteConfigAsync(_api, admin, "SiteDescription", newDescription);
        var refreshed = await client.GetAsync("/rss.xml");
        var refreshedDoc = XDocument.Parse(await refreshed.Content.ReadAsStringAsync());
        Assert.Equal(newDescription, refreshedDoc.Root!.Element("channel")!.Element("description")?.Value);
    }

    // ------------------------------------------------------------------ 旧 URL

    [Fact]
    public async Task 旧公开路径post_guid和post_slug_不被WebApi处理_不重定向_保留API按id查询()
    {
        var admin = await AdminAsync();
        var slug = $"legacy-url-{Guid.NewGuid():N}";
        var post = await SeoTestSupport.CreatePostAsync(_api, admin, publish: true, slug: slug);

        using var client = _fixture.CreateClient();
        var requestOptions = new HttpRequestMessage(HttpMethod.Get, $"/post/{post.Id}");
        var legacyGuid = await client.SendAsync(requestOptions);

        // 不重定向、不 200：WebApi 只保留 /api 路径；公开 /post/... 由 SSR/Nginx 负责
        Assert.Equal(HttpStatusCode.NotFound, legacyGuid.StatusCode);
        Assert.False(legacyGuid.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect);

        var legacySlug = await client.GetAsync($"/post/{slug}");
        Assert.Equal(HttpStatusCode.NotFound, legacySlug.StatusCode);

        // 保留的 API 按 id 查询仍可用（后台/内部使用）
        var byId = await _api.CallAsync<SeoPostDetail>(HttpMethod.Get, $"/api/posts/{post.Id}");
        Assert.Equal(HttpStatusCode.OK, byId.Status);
        Assert.Equal(post.Id, byId.Data!.Id);
        Assert.Equal(slug, byId.Data.Slug);
    }
}
