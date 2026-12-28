namespace Blog.Application.Interfaces
{
    /// <summary>
    /// 站点级 SEO 配置（对应 appsettings 的 <c>Site</c> 节）。
    ///
    /// <para><b>规范域名不存数据库</b>：它是部署属性（与外部链接、SSR、sitemap/RSS 共享同一值），
    /// 生产由环境变量 <c>Site__PublicBaseUrl</c>（.env 的 <c>SITE_PUBLIC_BASE_URL</c>）注入；
    /// 代码里**不写死生产域名**。开发环境缺省 <c>http://localhost:8080</c>。</para>
    ///
    /// <para>生产缺失/非法时启动即失败（见 Program.cs），绝不让 sitemap/RSS 生成 localhost 链接。</para>
    /// </summary>
    public sealed class SiteOptions
    {
        public const string SectionName = "Site";

        /// <summary>配置键：规范域名</summary>
        public const string PublicBaseUrlKey = "Site:PublicBaseUrl";

        /// <summary>开发环境缺省规范域名</summary>
        public const string DevelopmentDefaultBaseUrl = "http://localhost:8080";

        /// <summary>规范域名（如 <c>https://www.example.com</c>，不带尾斜杠）</summary>
        public string PublicBaseUrl { get; set; } = string.Empty;

        /// <summary>归一化后的基地址（去首尾空白与尾斜杠）</summary>
        public string BaseUrl => (PublicBaseUrl ?? string.Empty).Trim().TrimEnd('/');

        /// <summary>当前 BaseUrl 是否为合法的 http/https 绝对地址（运行时防御性检查）</summary>
        public bool IsValidBaseUrl()
        {
            var value = BaseUrl;
            return value.Length > 0
                   && Uri.TryCreate(value, UriKind.Absolute, out var uri)
                   && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        }

        /// <summary>
        /// 校验规范域名：必须是 http/https 绝对地址、无查询串/片段、根路径。
        /// 不合法直接抛 <see cref="InvalidOperationException"/>（启动期失败）。
        /// </summary>
        public void ValidatePublicBaseUrl()
        {
            var value = PublicBaseUrl?.Trim() ?? string.Empty;
            if (value.Length == 0)
                throw new InvalidOperationException(
                    "未配置 Site:PublicBaseUrl（环境变量 Site__PublicBaseUrl）。" +
                    "公开站点必须提供规范域名，禁止生成 localhost 链接。");

            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new InvalidOperationException(
                    "Site:PublicBaseUrl 必须是 http/https 绝对地址（如 http://localhost:8080 或 https://www.example.com）。");
            }

            if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
                throw new InvalidOperationException("Site:PublicBaseUrl 不能包含查询串或片段。");

            if (uri.AbsolutePath is not ("/" or ""))
                throw new InvalidOperationException("Site:PublicBaseUrl 只能包含协议、主机与可选端口，不能带路径。");
        }
    }
}
