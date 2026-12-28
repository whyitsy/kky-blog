namespace Blog.Application.Services.Seo
{
    /// <summary>
    /// 公开 SEO 端点（sitemap.xml / robots.txt / rss.xml）的内容生成。
    /// 只读已发布且未软删的内容；规范域名来自 <c>Site:PublicBaseUrl</c>。
    /// </summary>
    public interface ISeoService
    {
        /// <summary>公开可索引 URL 的 sitemap（只含新规范 slug 地址）</summary>
        Task<string> GetSitemapXmlAsync(CancellationToken cancellationToken = default);

        /// <summary>robots.txt（允许公开资源与 /api/files/ 媒体，屏蔽后台/登录/API）</summary>
        Task<string> GetRobotsTxtAsync(CancellationToken cancellationToken = default);

        /// <summary>最近已发布文章的 RSS 2.0（绝对 URL）</summary>
        Task<string> GetRssXmlAsync(CancellationToken cancellationToken = default);
    }
}
