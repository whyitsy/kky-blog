using Blog.Application.Interfaces;

namespace Blog.Tests.Infrastructure;

/// <summary>
/// 集成测试用的固定地理定位实现：不依赖真实 ip2region xdb 文件，结果可预测。
/// 真实库的解析由 <c>Ip2RegionGeoLocatorTests</c> 单独覆盖。
/// </summary>
public sealed class FakeIpGeoLocator : IIpGeoLocator
{
    public const string ChinaIp = "203.0.113.10";
    public const string UsaIp = "198.51.100.20";

    public IpGeoLocation? Locate(string? ipAddress) => ipAddress switch
    {
        ChinaIp => new IpGeoLocation("中国", "广东省", "深圳市"),
        UsaIp => new IpGeoLocation("美国", "加利福尼亚州", "洛杉矶"),
        _ => null,
    };
}
