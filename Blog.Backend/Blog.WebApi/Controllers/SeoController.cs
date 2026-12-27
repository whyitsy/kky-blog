using Blog.Application.Services.Seo;
using Microsoft.AspNetCore.Mvc;

namespace Blog.WebApi.Controllers
{
    /// <summary>
    /// 公开 SEO 端点（匿名）：<c>/sitemap.xml</c>、<c>/robots.txt</c>、<c>/rss.xml</c>。
    ///
    /// <para><b>为什么不在 /api 下</b>：这些是搜索引擎/阅读器按站点根路径发现的资源，
    /// Nginx 会精确匹配后反代到 WebApi；路径也与 <c>robots.txt</c> 里的 Sitemap 一致。</para>
    ///
    /// <para><b>缓存</b>：生成结果在服务端走 <see cref="ICacheService"/>（10 分钟 TTL + 内容变更主动失效）；
    /// 这里再给浏览器/代理一个短 <c>Cache-Control</c>（10 分钟），不宣称发布后即时可见。</para>
    ///
    /// <para>不接入任何 Search Console/Bing/百度自动数据，也不输出外部平台信息。</para>
    /// </summary>
    [ApiController]
    public class SeoController : ControllerBase
    {
        private const string CacheControlValue = "public,max-age=600";

        private readonly ISeoService _seo;

        public SeoController(ISeoService seo)
        {
            _seo = seo;
        }

        /// <summary>sitemap：只含新规范 slug 地址（首页/列表/归档/专栏/分类/标签/已发布文章）</summary>
        [HttpGet("/sitemap.xml")]
        public async Task<IActionResult> GetSitemap(CancellationToken cancellationToken)
        {
            var xml = await _seo.GetSitemapXmlAsync(cancellationToken);
            Response.Headers.CacheControl = CacheControlValue;
            return Content(xml, "application/xml; charset=utf-8");
        }

        /// <summary>robots.txt：允许 /、/assets/ 与 /api/files/，屏蔽后台/登录/API，声明 Sitemap</summary>
        [HttpGet("/robots.txt")]
        public async Task<IActionResult> GetRobots(CancellationToken cancellationToken)
        {
            var text = await _seo.GetRobotsTxtAsync(cancellationToken);
            Response.Headers.CacheControl = CacheControlValue;
            return Content(text, "text/plain; charset=utf-8");
        }

        /// <summary>RSS 2.0：最近已发布文章（绝对 URL、规范 slug 地址）</summary>
        [HttpGet("/rss.xml")]
        public async Task<IActionResult> GetRss(CancellationToken cancellationToken)
        {
            var xml = await _seo.GetRssXmlAsync(cancellationToken);
            Response.Headers.CacheControl = CacheControlValue;
            return Content(xml, "application/rss+xml; charset=utf-8");
        }
    }
}
