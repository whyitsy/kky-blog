using System.Globalization;
using System.Xml.Linq;
using Blog.Application.Common;
using Blog.Application.Common.Exceptions;
using Blog.Application.Interfaces;
using Blog.Application.Services.Site;
using Microsoft.Extensions.Options;

namespace Blog.Application.Services.Seo
{
    /// <summary>
    /// 公开 SEO 端点内容生成。
    ///
    /// <para><b>数据边界</b></para>
    /// 只读取已发布且未软删的文章/专栏（查询层带全局软删过滤器 + <c>PublishedAt != null</c>）；
    /// 草稿、软删、搜索页、私有路径绝不进入 sitemap/RSS。文章使用新的规范 slug 地址
    /// （<c>/post/{slug}</c>），不输出旧 GUID 地址，也不做任何旧 URL 301。
    ///
    /// <para><b>规范域名</b></para>
    /// 所有绝对 URL 来自 <c>Site:PublicBaseUrl</c>（<see cref="SiteOptions"/>）；
    /// 缓存键包含该域名，切换域名后不会读到旧链接缓存。
    ///
    /// <para><b>缓存</b></para>
    /// 结果走 <see cref="ICacheService"/>（10 分钟 TTL 兜底）；文章/分类/标签/专栏/站点配置
    /// 变更时各服务会清 <see cref="CacheKeys.SeoPrefix"/>，主动失效。网页响应另带
    /// 短 <c>Cache-Control</c>（见 SeoController）。
    /// </summary>
    public class SeoService : ISeoService
    {
        private static readonly TimeSpan SeoTtl = TimeSpan.FromMinutes(10);

        private const int RssMaxItems = 20;
        private const string Language = "zh-CN";

        private static readonly XNamespace SitemapNs = "http://www.sitemaps.org/schemas/sitemap/0.9";
        private static readonly XNamespace AtomNs = "http://www.w3.org/2005/Atom";

        private readonly IPostQueryRepository _postQuery;
        private readonly ICategoryQueryRepository _categoryQuery;
        private readonly ITagQueryRepository _tagQuery;
        private readonly ICollectionQueryRepository _collectionQuery;
        private readonly ISiteService _siteService;
        private readonly ICacheService _cache;
        private readonly SiteOptions _siteOptions;

        public SeoService(
            IPostQueryRepository postQuery,
            ICategoryQueryRepository categoryQuery,
            ITagQueryRepository tagQuery,
            ICollectionQueryRepository collectionQuery,
            ISiteService siteService,
            ICacheService cache,
            IOptions<SiteOptions> siteOptions)
        {
            _postQuery = postQuery;
            _categoryQuery = categoryQuery;
            _tagQuery = tagQuery;
            _collectionQuery = collectionQuery;
            _siteService = siteService;
            _cache = cache;
            _siteOptions = siteOptions.Value;
        }

        public Task<string> GetSitemapXmlAsync(CancellationToken cancellationToken = default)
        {
            var baseUrl = RequireBaseUrl();
            return _cache.GetOrCreateAsync(
                CacheKeys.Sitemap(baseUrl),
                ct => BuildSitemapXmlAsync(baseUrl, ct),
                SeoTtl,
                cacheNull: false,
                cancellationToken)!;
        }

        public Task<string> GetRobotsTxtAsync(CancellationToken cancellationToken = default)
        {
            var baseUrl = RequireBaseUrl();
            return _cache.GetOrCreateAsync(
                CacheKeys.Robots(baseUrl),
                _ => Task.FromResult(BuildRobotsTxt(baseUrl)),
                SeoTtl,
                cacheNull: false,
                cancellationToken)!;
        }

        public Task<string> GetRssXmlAsync(CancellationToken cancellationToken = default)
        {
            var baseUrl = RequireBaseUrl();
            return _cache.GetOrCreateAsync(
                CacheKeys.Rss(baseUrl),
                ct => BuildRssXmlAsync(baseUrl, ct),
                SeoTtl,
                cacheNull: false,
                cancellationToken)!;
        }

        // ---------------------------------------------------------------- build

        private async Task<string> BuildSitemapXmlAsync(string baseUrl, CancellationToken cancellationToken)
        {
            var posts = await _postQuery.GetPublishedForSeoAsync(take: null, cancellationToken);
            var categories = await _categoryQuery.GetForSeoAsync(cancellationToken);
            var tags = await _tagQuery.GetForSeoAsync(cancellationToken);
            var collections = await _collectionQuery.GetAllAsync(includeUnpublished: false, cancellationToken);

            DateTimeOffset? lastModified = posts.Count == 0
                ? null
                : posts
                .Select(p => p.UpdatedAt ?? p.PublishedAt)
                .Where(d => d.HasValue)
                .Select(d => d!.Value)
                .DefaultIfEmpty()
                .Max();

            var urls = new List<XElement>
            {
                SitemapUrl($"{baseUrl}/", lastModified),
                SitemapUrl($"{baseUrl}/posts", lastModified),
                SitemapUrl($"{baseUrl}/archive", lastModified),
                SitemapUrl($"{baseUrl}/collections"),
                SitemapUrl($"{baseUrl}/categories"),
                SitemapUrl($"{baseUrl}/tags"),
            };

            foreach (var collection in collections)
            {
                if (!string.IsNullOrWhiteSpace(collection.Slug))
                    urls.Add(SitemapUrl($"{baseUrl}/collections/{collection.Slug}"));
            }

            foreach (var category in categories)
            {
                if (!string.IsNullOrWhiteSpace(category.Slug))
                    urls.Add(SitemapUrl($"{baseUrl}/categories/{category.Slug}"));
            }

            foreach (var tag in tags)
            {
                if (!string.IsNullOrWhiteSpace(tag.Slug))
                    urls.Add(SitemapUrl($"{baseUrl}/tags/{tag.Slug}"));
            }

            foreach (var post in posts)
            {
                if (string.IsNullOrWhiteSpace(post.Slug)) continue;
                urls.Add(SitemapUrl($"{baseUrl}/post/{post.Slug}", post.UpdatedAt ?? post.PublishedAt));
            }

            var root = new XElement(SitemapNs + "urlset", urls);

            return XmlHeader + root.ToString(SaveOptions.DisableFormatting);
        }

        private async Task<string> BuildRssXmlAsync(string baseUrl, CancellationToken cancellationToken)
        {
            var site = await _siteService.GetConfigAsync(cancellationToken);
            var posts = await _postQuery.GetPublishedForSeoAsync(RssMaxItems, cancellationToken);

            var siteName = string.IsNullOrWhiteSpace(site.SiteName) ? "My Blog" : site.SiteName.Trim();
            var description = string.IsNullOrWhiteSpace(site.SiteDescription)
                ? siteName
                : site.SiteDescription.Trim();

            DateTimeOffset? latest = posts.Count == 0
                ? null
                : posts
                .Select(p => p.UpdatedAt ?? p.PublishedAt)
                .Where(d => d.HasValue)
                .Select(d => d!.Value)
                .DefaultIfEmpty()
                .Max();

            var channel = new XElement("channel",
                new XElement("title", siteName),
                new XElement("link", $"{baseUrl}/"),
                new XElement("description", description),
                new XElement("language", Language),
                new XElement("lastBuildDate", FormatRssDate(latest ?? DateTimeOffset.UtcNow)),
                new XElement(AtomNs + "link",
                    new XAttribute("href", $"{baseUrl}/rss.xml"),
                    new XAttribute("rel", "self"),
                    new XAttribute("type", "application/rss+xml")));

            foreach (var post in posts)
            {
                if (string.IsNullOrWhiteSpace(post.Slug) || !post.PublishedAt.HasValue) continue;

                var link = $"{baseUrl}/post/{post.Slug}";
                channel.Add(new XElement("item",
                    new XElement("title", post.Title),
                    new XElement("link", link),
                    new XElement("guid", new XAttribute("isPermaLink", "true"), link),
                    new XElement("pubDate", FormatRssDate(post.PublishedAt.Value)),
                    new XElement("description", post.Summary ?? string.Empty)));
            }

            var rss = new XElement("rss",
                new XAttribute("version", "2.0"),
                new XAttribute(XNamespace.Xmlns + "atom", AtomNs.NamespaceName),
                channel);

            return XmlHeader + rss.ToString(SaveOptions.DisableFormatting);
        }

        private static string BuildRobotsTxt(string baseUrl) => string.Join("\n",
        [
            "User-agent: *",
            "Allow: /",
            "Allow: /assets/",
            "Disallow: /admin",
            "Disallow: /me",
            "Disallow: /login",
            "Disallow: /auth",
            // /api 整体禁止抓取；/api/files/ 是封面/OG/正文图，必须显式允许
            // （按最长匹配规则，Allow: /api/files/ 优先于 Disallow: /api）
            "Disallow: /api",
            "Allow: /api/files/",
            string.Empty,
            $"Sitemap: {baseUrl}/sitemap.xml",
            string.Empty,
        ]);

        private static XElement SitemapUrl(string location, DateTimeOffset? lastModified = null)
        {
            var element = new XElement(SitemapNs + "url",
                new XElement(SitemapNs + "loc", location));

            if (lastModified.HasValue)
            {
                element.Add(new XElement(SitemapNs + "lastmod", FormatIsoDate(lastModified.Value)));
            }

            return element;
        }

        private const string XmlHeader = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n";

        private static string FormatIsoDate(DateTimeOffset value) =>
            value.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);

        private static string FormatRssDate(DateTimeOffset value) =>
            value.ToUniversalTime().ToString("R", CultureInfo.InvariantCulture);

        private string RequireBaseUrl()
        {
            var baseUrl = _siteOptions.BaseUrl;
            if (string.IsNullOrWhiteSpace(baseUrl) || !_siteOptions.IsValidBaseUrl())
                throw new BusinessException(
                    "站点规范域名未配置（Site:PublicBaseUrl），无法生成 SEO 地址",
                    ErrorCodes.BusinessRule);

            return baseUrl;
        }
    }
}
