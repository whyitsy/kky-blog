using System.Net;
using Blog.Application.Services.Analytics;

namespace Blog.Tests.Unit;

public sealed class ClientIpResolverTests
{
    private static readonly string[] TrustedCidrs =
    [
        "127.0.0.1/32", "::1/128", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7",
    ];

    [Fact]
    public void 可信代理转发的XFF被采信()
    {
        // Nginx 在 Docker 私网（172.18.x）里，覆盖 X-Forwarded-For 为真实客户端 IP
        var result = ClientIpResolver.Resolve(
            IPAddress.Parse("172.18.0.5"), "203.0.113.10", TrustedCidrs);
        Assert.Equal("203.0.113.10", result);
    }

    [Fact]
    public void 公网客户端直连时忽略其自带的XFF()
    {
        var result = ClientIpResolver.Resolve(
            IPAddress.Parse("198.51.100.7"), "1.2.3.4", TrustedCidrs);
        Assert.Equal("198.51.100.7", result);
    }

    [Fact]
    public void 多段XFF从右往左跳过可信代理_防伪造第一段()
    {
        // 模拟「追加式」代理：客户端伪造 1.2.3.4，Nginx 追加真实客户端 203.0.113.10
        var result = ClientIpResolver.Resolve(
            IPAddress.Parse("172.18.0.5"), "1.2.3.4, 203.0.113.10", TrustedCidrs);
        Assert.Equal("203.0.113.10", result);
    }

    [Fact]
    public void 跳过XFF链中的内网代理()
    {
        var result = ClientIpResolver.Resolve(
            IPAddress.Parse("127.0.0.1"), "203.0.113.10, 10.0.0.5", TrustedCidrs);
        Assert.Equal("203.0.113.10", result);
    }

    [Fact]
    public void 无连接地址时按可信处理XFF()
    {
        var result = ClientIpResolver.Resolve(null, "203.0.113.10", TrustedCidrs);
        Assert.Equal("203.0.113.10", result);
    }

    [Fact]
    public void 无XFF时取连接地址()
    {
        var result = ClientIpResolver.Resolve(IPAddress.Parse("172.18.0.5"), null, TrustedCidrs);
        Assert.Equal("172.18.0.5", result);
    }

    [Fact]
    public void IPv4映射IPv6归一为IPv4()
    {
        var mapped = IPAddress.Parse("::ffff:203.0.113.10");
        Assert.Equal("203.0.113.10", ClientIpResolver.Resolve(mapped, null, TrustedCidrs));
        Assert.Equal("203.0.113.10", ClientIpResolver.Normalize(mapped)!.ToString());
    }

    [Fact]
    public void 公网IPv6直连忽略XFF()
    {
        var result = ClientIpResolver.Resolve(
            IPAddress.Parse("2001:db8::1"), "203.0.113.10", TrustedCidrs);
        Assert.Equal("2001:db8::1", result);
    }

    [Fact]
    public void 非法XFF段被忽略()
    {
        var result = ClientIpResolver.Resolve(
            IPAddress.Parse("172.18.0.5"), "not-an-ip, 203.0.113.10", TrustedCidrs);
        Assert.Equal("203.0.113.10", result);

        var onlyInvalid = ClientIpResolver.Resolve(
            IPAddress.Parse("172.18.0.5"), "not-an-ip", TrustedCidrs);
        Assert.Equal("172.18.0.5", onlyInvalid);
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("10.0.0.1", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("192.168.1.1", true)]
    [InlineData("169.254.1.1", true)]
    [InlineData("100.64.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("fc00::1", true)]
    [InlineData("203.0.113.10", false)]
    [InlineData("114.114.114.114", false)]
    [InlineData("2001:db8::1", false)]
    public void 内网与回环地址判定(string ip, bool expected)
    {
        Assert.Equal(expected, ClientIpResolver.IsPrivateOrLoopback(IPAddress.Parse(ip)));
    }
}
