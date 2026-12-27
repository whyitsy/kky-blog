using Blog.Infrastructure.Analytics;

namespace Blog.Tests.Unit;

public sealed class Ip2RegionGeoLocatorTests
{
    [Theory]
    [InlineData("中国|0|广东省|深圳市|电信", "中国", "广东省", "深圳市")]
    [InlineData("美国|0|加利福尼亚州|洛杉矶|", "美国", "加利福尼亚州", "洛杉矶")]
    [InlineData("中国|0|0|0|移动", "中国", null, null)]
    [InlineData("0|0|0|0|0", null, null, null)]
    [InlineData("", null, null, null)]
    [InlineData(null, null, null, null)]
    public void 解析xdb区划串(string? region, string? country, string? province, string? city)
    {
        var parsed = Ip2RegionGeoLocator.ParseRegion(region);

        if (country is null && province is null && city is null)
        {
            Assert.Null(parsed);
            return;
        }

        Assert.NotNull(parsed);
        Assert.Equal(country, parsed!.Country);
        Assert.Equal(province, parsed.Region);
        Assert.Equal(city, parsed.City);
    }

    [Fact]
    public void 内网回环与非法IP不解析地域()
    {
        using var locator = new Ip2RegionGeoLocator(XdbPath());

        Assert.Null(locator.Locate(null));
        Assert.Null(locator.Locate("not-an-ip"));
        Assert.Null(locator.Locate("127.0.0.1"));
        Assert.Null(locator.Locate("10.0.0.1"));
        Assert.Null(locator.Locate("192.168.1.1"));
        Assert.Null(locator.Locate("::1"));
        Assert.Null(locator.Locate("2001:db8::1")); // IPv4 xdb 不解析 IPv6
    }

    [Fact]
    public void 真实xdb能解析公网IPv4且不调用在线API()
    {
        // 随仓库分发的 ip2region_v4.xdb（Apache-2.0 OR MIT；来源见同目录 README）
        using var locator = new Ip2RegionGeoLocator(XdbPath());
        var location = locator.Locate("114.114.114.114");

        Assert.NotNull(location);
        Assert.Equal("中国", location!.Country);
        Assert.NotNull(location.Region);
    }

    private static string XdbPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Blog.Backend.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var path = Path.Combine(dir!.FullName, "Blog.WebApi", "ip2region", "ip2region_v4.xdb");
        Assert.True(File.Exists(path), $"离线 IP 库文件应随仓库分发：{path}");
        return path;
    }
}
