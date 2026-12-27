namespace Blog.Application.Interfaces
{
    /// <summary>
    /// 公开页 SSR 服务与 WebApi 之间的内部只读调用配置（appsettings 的 <c>Ssr</c> 节）。
    ///
    /// <para><b>用途</b>：SSR 与 WebApi 同容器网络部署，所有页面预取请求来自同一个容器 IP。
    /// 若不区分，SSR 的预取会和普通读者共用同一个每 IP 限流桶：流量稍大时 SSR 收到 429，
    /// 被渲染成整站 5xx；或者 SSR 突发把读者自己的桶打空。SSR 在调用公开只读接口时
    /// 附带 <c>X-SSR-Internal-Token</c>（值为本配置），WebApi 校验通过后只对
    /// <b> GET/HEAD 且非 /api/admin、非 /api/auth</b> 的公开读取免除限流。</para>
    ///
    /// <para><b>密钥</b>：<see cref="InternalToken"/> 不写进仓库，生产必须通过环境变量
    /// <c>Ssr__InternalToken</c>（.env 的 <c>SSR_INTERNAL_TOKEN</c>）注入，至少 32 字节随机值；
    /// 未配置时该能力整体关闭（不绕过任何限流），SSR 与读者共用桶——功能可用但高峰可能被限流。</para>
    /// </summary>
    public class SsrOptions
    {
        public const string SectionName = "Ssr";

        /// <summary>SSR 调用 WebApi 内部只读接口时携带的请求头名</summary>
        public const string InternalTokenHeaderName = "X-SSR-Internal-Token";

        /// <summary>内部只读调用令牌；空/空白表示关闭免除限流（不报错，不影响站点启动）</summary>
        public string InternalToken { get; set; } = string.Empty;

        /// <summary>是否已配置有效令牌</summary>
        public bool IsConfigured => !string.IsNullOrWhiteSpace(InternalToken);
    }
}
