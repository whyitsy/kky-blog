using System.Security.Cryptography;
using System.Text;
using Blog.Application.Interfaces;

namespace Blog.WebApi.Security
{
    /// <summary>
    /// SSR → WebApi 内部令牌校验：只接受单一请求头值、等长且常量时间相等；未配置令牌一律拒绝。
    /// 供限流豁免（公开只读 GET/HEAD）与内部上报接口（PATCH/POST 指标/SEO 事件）共用。
    /// </summary>
    internal static class SsrTokenValidator
    {
        public static bool IsValid(HttpRequest request, string? configuredToken)
        {
            if (string.IsNullOrWhiteSpace(configuredToken)) return false;
            if (!request.Headers.TryGetValue(SsrOptions.InternalTokenHeaderName, out var values)
                || values.Count != 1)
                return false;
            var provided = values.ToString();
            if (provided.Length == 0) return false;
            var expected = Encoding.UTF8.GetBytes(configuredToken.Trim());
            var actual = Encoding.UTF8.GetBytes(provided.Trim());
            return expected.Length == actual.Length && CryptographicOperations.FixedTimeEquals(expected, actual);
        }
    }
}
