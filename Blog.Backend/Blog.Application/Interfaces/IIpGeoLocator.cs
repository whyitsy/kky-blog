namespace Blog.Application.Interfaces
{
    /// <summary>离线 IP 地理定位结果（字段可空：库缺失或无法解析时为 null）</summary>
    public sealed record IpGeoLocation(string? Country, string? Region, string? City);

    /// <summary>
    /// 离线 IP 地理定位抽象。实现必须使用本地数据文件（如 ip2region xdb），
    /// **禁止调用任何在线 IP API**；也绝不能让查询异常影响事件采集。
    /// </summary>
    public interface IIpGeoLocator
    {
        /// <summary>解析 IP 对应的国家/省/市；无法解析或非公网地址时返回 null</summary>
        IpGeoLocation? Locate(string? ipAddress);
    }

    /// <summary>未配置离线库时的空实现（地域字段保持为空，不影响其他功能）</summary>
    public sealed class NullIpGeoLocator : IIpGeoLocator
    {
        public static readonly NullIpGeoLocator Instance = new();

        public IpGeoLocation? Locate(string? ipAddress) => null;
    }
}
