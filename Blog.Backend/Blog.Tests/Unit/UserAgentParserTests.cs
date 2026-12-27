using Blog.Application.Services.Analytics;

namespace Blog.Tests.Unit;

public sealed class UserAgentParserTests
{
    [Fact]
    public void 桌面Chrome_识别为desktop_chrome_windows()
    {
        var info = UserAgentParser.Parse(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");

        Assert.False(info.IsBot);
        Assert.Equal("desktop", info.DeviceType);
        Assert.Equal("chrome", info.Browser);
        Assert.Equal("windows", info.Os);
    }

    [Theory]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1",
        "mobile", "safari", "ios")]
    [InlineData("Mozilla/5.0 (iPad; CPU OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1",
        "tablet", "safari", "ios")]
    [InlineData("Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Mobile Safari/537.36",
        "mobile", "chrome", "android")]
    [InlineData("Mozilla/5.0 (Linux; Android 13; SM-X700) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36",
        "tablet", "chrome", "android")]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36 Edg/120.0.0.0",
        "desktop", "edge", "macos")]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64; rv:121.0) Gecko/20100101 Firefox/121.0",
        "desktop", "firefox", "linux")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36 OPR/106.0.0.0",
        "desktop", "opera", "windows")]
    public void 常见浏览器与设备识别(string ua, string device, string browser, string os)
    {
        var info = UserAgentParser.Parse(ua);

        Assert.False(info.IsBot);
        Assert.Equal(device, info.DeviceType);
        Assert.Equal(browser, info.Browser);
        Assert.Equal(os, info.Os);
    }

    [Theory]
    [InlineData("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)")]
    [InlineData("Mozilla/5.0 (compatible; bingbot/2.0; +http://www.bing.com/bingbot.htm)")]
    [InlineData("Mozilla/5.0 (compatible; Baiduspider/2.0; +http://www.baidu.com/search/spider.html)")]
    [InlineData("curl/8.5.0")]
    [InlineData("Wget/1.21.4")]
    [InlineData("python-requests/2.31.0")]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) HeadlessChrome/120.0.0.0 Safari/537.36")]
    [InlineData("kube-probe/1.29")]
    [InlineData("ELB-HealthChecker/2.0")]
    [InlineData("Slackbot-LinkExpanding 1.0 (+https://api.slack.com/robots)")]
    public void 爬虫与健康检查识别为机器人(string ua)
    {
        var info = UserAgentParser.Parse(ua);

        Assert.True(info.IsBot, $"应识别为机器人：{ua}");
        Assert.Equal("bot", info.DeviceType);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void 空UA视为机器人(string? ua)
    {
        var info = UserAgentParser.Parse(ua);

        Assert.True(info.IsBot);
        Assert.Equal("bot", info.DeviceType);
        Assert.Equal("other", info.Browser);
        Assert.Equal("other", info.Os);
    }

    [Fact]
    public void 正常的CUBOT手机UA不应被误判为机器人()
    {
        // "CUBOT X30" 里含 "BOT " 子串：通用 bot 标记若不做边界会出现误杀
        var info = UserAgentParser.Parse(
            "Mozilla/5.0 (Linux; Android 13; CUBOT X30) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Mobile Safari/537.36");

        Assert.False(info.IsBot);
        Assert.Equal("mobile", info.DeviceType);
    }

    [Fact]
    public void WhatsApp应用内浏览器按真实移动端统计_不视为机器人()
    {
        var info = UserAgentParser.Parse(
            "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Mobile Safari/537.36 WhatsApp/2.24.1");

        Assert.False(info.IsBot);
        Assert.Equal("mobile", info.DeviceType);
    }
}
