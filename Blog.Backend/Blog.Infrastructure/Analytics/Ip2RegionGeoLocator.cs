using System.Net;
using System.Net.Sockets;
using Blog.Application.Interfaces;
using Blog.Application.Services.Analytics;
using IP2Region.Net.Abstractions;
using IP2Region.Net.XDB;

namespace Blog.Infrastructure.Analytics
{
    /// <summary>
    /// 离线 IP 地理定位：IP2Region.Net（Apache-2.0）+ ip2region v4 xdb 数据文件（随仓库分发）。
    /// 只读本地文件，**不调用任何在线 API**；解析失败/内网地址/IPv6 一律返回 null。
    /// </summary>
    public sealed class Ip2RegionGeoLocator : IIpGeoLocator, IDisposable
    {
        private readonly ISearcher _searcher;

        public Ip2RegionGeoLocator(string xdbPath, CachePolicy cachePolicy = CachePolicy.Content)
        {
            _searcher = new Searcher(cachePolicy, xdbPath);
        }

        public IpGeoLocation? Locate(string? ipAddress)
        {
            if (string.IsNullOrWhiteSpace(ipAddress)) return null;
            if (!IPAddress.TryParse(ipAddress.Trim(), out var ip)) return null;

            var normalized = ClientIpResolver.Normalize(ip);
            if (normalized is null) return null;
            if (normalized.AddressFamily != AddressFamily.InterNetwork) return null;
            if (ClientIpResolver.IsPrivateOrLoopback(normalized)) return null;

            string? region;
            try
            {
                region = _searcher.Search(normalized.ToString());
            }
            catch
            {
                return null;
            }

            return ParseRegion(region);
        }

        /// <summary>
        /// 解析 xdb 区划串（<c>国家|区域|省份|城市|ISP</c>），如 <c>中国|0|广东省|深圳市|电信</c>。
        /// 第 1 段→Country、第 3 段→Region、第 4 段→City；值为 0/空串视为未知；ISP 不落库。
        /// </summary>
        public static IpGeoLocation? ParseRegion(string? region)
        {
            if (string.IsNullOrWhiteSpace(region)) return null;
            var parts = region.Split('|');

            string? Clean(int index)
            {
                if (index >= parts.Length) return null;
                var value = parts[index].Trim();
                return value.Length == 0 || value == "0" ? null : value;
            }

            var country = Clean(0);
            var province = Clean(2);
            var city = Clean(3);
            if (country is null && province is null && city is null) return null;

            return new IpGeoLocation(country, province, city);
        }

        public void Dispose() => _searcher.Dispose();
    }
}
