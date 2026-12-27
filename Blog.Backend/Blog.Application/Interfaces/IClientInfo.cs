namespace Blog.Application.Interfaces
{
    /// <summary>
    /// 当前请求的客户端信息（IP / UA / Host / HTTPS）。
    /// IP 只从连接地址或**可信代理**转发的 <c>X-Forwarded-For</c> 取得，绝不盲信任意客户端自带的头。
    /// 限流中间件与匿名采集共用这一份解析结果，避免两处各写一套信任边界。
    /// </summary>
    public interface IClientInfo
    {
        /// <summary>规范化后的客户端 IP（IPv4-mapped IPv6 会归一为 IPv4）；无法确定时为 null</summary>
        string? IpAddress { get; }

        /// <summary>原始 User-Agent 头（缺失时为空字符串）</summary>
        string UserAgent { get; }

        /// <summary>请求 Host（去掉端口与 IPv6 方括号后的小写主机名）</summary>
        string Host { get; }

        /// <summary>当前请求是否走 HTTPS（直接 HTTPS 或可信代理声明）</summary>
        bool IsHttps { get; }
    }
}
