using System.Net;
using Blog.Tests.Infrastructure;

namespace Blog.Tests.Integration;

// ---- SEO 测试用响应模型（只声明用到的字段，避免与后端 DTO 强耦合）----

public sealed record SeoPostDetail(
    Guid Id,
    string Title,
    string Slug,
    string? SeoTitle,
    string? MetaDescription,
    string? OgImage,
    DateTimeOffset? PublishedAt,
    int ViewCount,
    int Version,
    Guid? CreatedByUserId,
    string? CategorySlug,
    List<SeoTagBrief> Tags);

public sealed record SeoTagBrief(Guid Id, string Name, string Slug);

public sealed record SeoPostCard(
    Guid Id,
    string Title,
    string Slug,
    Guid? CategoryId,
    string? CategoryName,
    string? CategorySlug,
    List<SeoTagBrief> Tags);

public sealed record SeoPaged<T>(List<T> Items, int Total);

public sealed record SeoArchiveItem(Guid Id, string Title, string Slug, DateTimeOffset PublishedAt);

public sealed record SeoArchiveGroup(int Year, int Month, List<SeoArchiveItem> Items);

public sealed record SeoCollectionPost(Guid Id, string Title, string Slug);

public sealed record SeoCollectionDetail(Guid Id, string Slug, List<SeoCollectionPost> Posts);

public sealed record SeoCollectionBrief(Guid Id, string Slug, int Version);

public sealed record SeoCategory(Guid Id, string Name, string Slug, int PostCount, int Version);

public sealed record SeoTag(Guid Id, string Name, string Slug, int PostCount, int Version);

public sealed record SeoSiteConfig(
    string SiteName,
    string? SiteDescription,
    string? SiteDefaultOgImage,
    string? SiteVerificationGoogle,
    string? SiteVerificationBing,
    string? SiteVerificationBaidu,
    DateTimeOffset? FoundingDate,
    Dictionary<string, int> Versions);

public sealed record SeoBackfillResult(
    int PostsUpdated,
    int CategoriesUpdated,
    int TagsUpdated,
    int TotalUpdated,
    int PostsRemaining,
    int CategoriesRemaining,
    int TagsRemaining,
    int TotalRemaining,
    int Limit);

/// <summary>SEO/slug 集成测试的公共构造辅助（只走真实 HTTP 接口，不直接写库）。</summary>
public static class SeoTestSupport
{
    public const string GoodMediaUrl = "/api/files/2026/09/0123456789abcdef0123456789abcdef.webp";
    public const string GoodOgImageUrl = "/api/files/2026/09/fedcba9876543210fedcba9876543210.webp";
    public const string EvilMediaUrl = "https://evil.com/x.png";

    public static async Task<SeoPostDetail> CreatePostAsync(
        ApiClient api,
        string token,
        bool publish = true,
        string? slug = null,
        string? seoTitle = null,
        string? metaDescription = null,
        string? ogImage = null,
        Guid? categoryId = null,
        List<Guid>? tagIds = null,
        string? title = null,
        string? content = null,
        List<Guid>? collectionIds = null)
    {
        var (status, code, data, message) = await api.CallAsync<SeoPostDetail>(
            HttpMethod.Post, "/api/posts", token,
            new
            {
                title = title ?? $"SEO测试文章-{Guid.NewGuid():N}",
                content = content ?? "正文内容，用于 SEO 测试。",
                summary = (string?)null,
                coverImage = "",
                categoryId,
                tagIds = tagIds ?? [],
                collectionIds = collectionIds ?? [],
                authorId = (Guid?)null,
                publish,
                slug,
                seoTitle,
                metaDescription,
                ogImage,
            });

        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
            $"创建文章失败 status={status} code={code} message={message}");
        return data!;
    }

    public static async Task<SeoCategory> CreateCategoryAsync(
        ApiClient api, string token, string? name = null, string? slug = null)
    {
        var (status, code, data, message) = await api.CallAsync<SeoCategory>(
            HttpMethod.Post, "/api/categories", token,
            new { name = name ?? $"SEO分类-{Guid.NewGuid():N}", slug });

        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
            $"创建分类失败 status={status} code={code} message={message}");
        return data!;
    }

    public static async Task<SeoTag> CreateTagAsync(
        ApiClient api, string token, string? name = null, string? slug = null)
    {
        var (status, code, data, message) = await api.CallAsync<SeoTag>(
            HttpMethod.Post, "/api/tags", token,
            new { name = name ?? $"SEO标签-{Guid.NewGuid():N}", slug });

        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
            $"创建标签失败 status={status} code={code} message={message}");
        return data!;
    }

    public static async Task<SeoSiteConfig> GetSiteConfigAsync(ApiClient api)
    {
        var (status, code, data, message) = await api.CallAsync<SeoSiteConfig>(
            HttpMethod.Get, "/api/site/config");

        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
            $"读取站点配置失败 status={status} code={code} message={message}");
        return data!;
    }

    public static async Task<int> VersionOfConfigAsync(ApiClient api, string key)
    {
        var config = await GetSiteConfigAsync(api);
        return config.Versions.TryGetValue(key, out var version) ? version : 0;
    }

    public static async Task<SeoSiteConfig> PutSiteConfigAsync(
        ApiClient api, string token, string key, string value, int? version = null)
    {
        var (status, code, data, message) = await api.CallAsync<SeoSiteConfig>(
            HttpMethod.Put, "/api/site/config", token,
            new { key, value, version = version ?? await VersionOfConfigAsync(api, key) });

        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
            $"更新站点配置 {key} 失败 status={status} code={code} message={message}");
        return data!;
    }
}
