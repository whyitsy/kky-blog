using System.Net;
using System.Net.Sockets;

namespace Blog.Application.Services.Analytics
{
    /// <summary>
    /// 从连接地址与（可选）<c>X-Forwarded-For</c> 提取客户端 IP。
    ///
    /// <para><b>信任边界</b>：生产链路是 Caddy → Nginx → WebApi，Nginx 用
    /// <c>proxy_set_header X-Forwarded-For $remote_addr;</c> 覆盖该头，且 WebApi 端口不对外暴露。
    /// 这里仍然只采信来自可信代理网段（默认回环 + 私网）的请求所带的 XFF：
    /// 公网客户端直连时自带的 XFF 一律忽略，只取其连接地址。</para>
    ///
    /// <para>XFF 为多段时从右往左跳过可信代理，取第一个非代理地址，避免「追加式」代理下
    /// 客户端伪造第一段造成绕过（与限流中间件共用同一份解析）。</para>
    /// </summary>
    public static class ClientIpResolver
    {
        /// <summary>
        /// 解析客户端 IP。连接地址为空（例如进程内 TestServer / 极端无连接信息场景）时按可信代理处理
        /// （否则开发与测试环境永远取不到 IP）。
        /// </summary>
        public static string? Resolve(
            IPAddress? remoteIpAddress, string? xForwardedFor, IReadOnlyList<string>? trustedProxyCidrs)
        {
            var remote = Normalize(remoteIpAddress);
            var networks = ParseCidrs(trustedProxyCidrs);

            var remoteIsTrusted = remote is null || IsInNetworks(remote, networks);
            if (!remoteIsTrusted)
                return remote?.ToString();

            if (!string.IsNullOrWhiteSpace(xForwardedFor))
            {
                var candidates = new List<IPAddress>();
                foreach (var part in xForwardedFor.Split(','))
                {
                    if (TryParseIp(part.Trim(), out var ip))
                        candidates.Add(ip);
                }

                // 从右往左找第一个「非可信代理」地址：最靠近服务端的真实客户端。
                for (var i = candidates.Count - 1; i >= 0; i--)
                {
                    if (IsInNetworks(candidates[i], networks))
                        continue;
                    return candidates[i].ToString();
                }

                // 整条链都是内网地址（例如局域网访客）：返回最左端原始值
                if (candidates.Count > 0)
                    return candidates[0].ToString();
            }

            return remote?.ToString();
        }

        /// <summary>把 IPv4-mapped IPv6 归一成 IPv4，并去掉 IPv6 scope id，保证入库字符串稳定</summary>
        public static IPAddress? Normalize(IPAddress? ip)
        {
            if (ip is null) return null;
            if (ip.IsIPv4MappedToIPv6)
                return ip.MapToIPv4();
            if (ip.AddressFamily == AddressFamily.InterNetworkV6 && ip.ScopeId != 0)
                return new IPAddress(ip.GetAddressBytes());
            return ip;
        }

        /// <summary>内网/回环/链路本地/CGNAT 等非公网地址（不入地域统计）</summary>
        public static bool IsPrivateOrLoopback(IPAddress ip)
        {
            var normalized = Normalize(ip);
            if (normalized is null) return true;
            if (IPAddress.IsLoopback(normalized)) return true;

            if (normalized.AddressFamily == AddressFamily.InterNetworkV6)
            {
                return normalized.IsIPv6LinkLocal
                       || normalized.IsIPv6SiteLocal
                       || normalized.IsIPv6UniqueLocal
                       || normalized.IsIPv6Multicast
                       || normalized.Equals(IPAddress.IPv6Any);
            }

            var bytes = normalized.GetAddressBytes();
            if (bytes.Length != 4) return true;

            return bytes[0] == 10
                   || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                   || (bytes[0] == 192 && bytes[1] == 168)
                   || (bytes[0] == 169 && bytes[1] == 254)
                   || (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
                   || bytes[0] == 127
                   || bytes[0] == 0;
        }

        private static bool TryParseIp(string value, out IPAddress ip)
        {
            ip = IPAddress.None;
            if (string.IsNullOrWhiteSpace(value)) return false;

            // 容忍带引号/方括号或 IPv4:port 的常见写法；IPv6 本身含多个冒号，不做端口拆分
            var text = value.Trim().Trim('"');
            if (text.StartsWith('['))
            {
                var close = text.IndexOf(']');
                if (close > 1) text = text[1..close];
            }
            else if (text.Count(c => c == ':') == 1)
            {
                var colon = text.IndexOf(':');
                text = text[..colon];
            }

            if (!IPAddress.TryParse(text, out var parsed)) return false;
            var normalized = Normalize(parsed);
            if (normalized is null) return false;
            ip = normalized;
            return true;
        }

        private static (IPAddress Network, int PrefixLength)[] ParseCidrs(IReadOnlyList<string>? cidrs)
        {
            if (cidrs is null || cidrs.Count == 0) return [];
            var result = new List<(IPAddress, int)>();
            foreach (var raw in cidrs)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var text = raw.Trim();
                var slash = text.IndexOf('/');
                string addressPart;
                int prefix;
                if (slash >= 0)
                {
                    addressPart = text[..slash];
                    if (!int.TryParse(text[(slash + 1)..], out prefix)) continue;
                }
                else
                {
                    addressPart = text;
                    prefix = -1;
                }

                if (!IPAddress.TryParse(addressPart, out var network)) continue;
                var maxPrefix = network.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
                if (prefix < 0) prefix = maxPrefix;
                if (prefix > maxPrefix) continue;
                result.Add((Normalize(network)!, prefix));
            }
            return result.ToArray();
        }

        private static bool IsInNetworks(IPAddress ip, (IPAddress Network, int PrefixLength)[] networks)
        {
            foreach (var (network, prefix) in networks)
            {
                if (Matches(ip, network, prefix)) return true;
            }
            return false;
        }

        private static bool Matches(IPAddress ip, IPAddress network, int prefixLength)
        {
            var ipBytes = ip.GetAddressBytes();
            var netBytes = network.GetAddressBytes();
            if (ipBytes.Length != netBytes.Length) return false;

            var fullBytes = prefixLength / 8;
            var remainingBits = prefixLength % 8;
            for (var i = 0; i < fullBytes; i++)
            {
                if (ipBytes[i] != netBytes[i]) return false;
            }
            if (remainingBits == 0) return true;

            var mask = (byte)(0xFF << (8 - remainingBits));
            return (ipBytes[fullBytes] & mask) == (netBytes[fullBytes] & mask);
        }
    }
}
