using System.Text.Json;
using Blog.Application.Interfaces;
using Blog.Domain.Entities;
using Blog.Domain.IRepository;

namespace Blog.Application.Services.Analytics
{
    /// <summary>
    /// 采集服务：逐条校验后批量插入。
    ///
    /// <para><b>服务端权威</b>：OccurredAt（服务端时间）、VisitorId（Cookie/回退）、IpAddress、
    /// UA 解析、IsBot、来源归类、离线地理信息都由服务端生成；客户端伪造的同名字段不会读取。</para>
    ///
    /// <para><b>计数语义</b>：<c>accepted</c> = 通过校验的事件数（含批内重复 eventId 与数据库已存在的
    /// 幂等事件，重复按成功处理）；<c>rejected</c> = 校验失败的事件数；两者之和恒等于请求事件数。</para>
    /// </summary>
    public sealed class AnalyticsCollectService : IAnalyticsCollectService
    {
        private readonly IAnalyticsEventRepository _events;
        private readonly IClientInfo _clientInfo;
        private readonly IIpGeoLocator _geoLocator;
        private readonly AnalyticsOptions _options;
        private readonly TimeProvider _timeProvider;

        public AnalyticsCollectService(
            IAnalyticsEventRepository events,
            IClientInfo clientInfo,
            IIpGeoLocator geoLocator,
            AnalyticsOptions options,
            TimeProvider timeProvider)
        {
            _events = events;
            _clientInfo = clientInfo;
            _geoLocator = geoLocator;
            _options = options;
            _timeProvider = timeProvider;
        }

        public async Task<AnalyticsCollectResultDto> CollectAsync(
            IReadOnlyList<JsonElement> events, Guid visitorId, CancellationToken cancellationToken = default)
        {
            var now = _timeProvider.GetUtcNow();
            var client = _clientInfo;
            var ipAddress = client.IpAddress;
            var userAgent = UserAgentParser.Parse(client.UserAgent);

            var siteHosts = new List<string>(_options.SiteHosts) { client.Host };

            IpGeoLocation? geo = null;
            if (!userAgent.IsBot && !string.IsNullOrWhiteSpace(ipAddress))
            {
                try
                {
                    geo = _geoLocator.Locate(ipAddress);
                }
                catch
                {
                    // 地理库异常绝不能影响事件采集；地域字段留空即可
                    geo = null;
                }
            }

            var accepted = 0;
            var rejected = 0;
            var seenEventIds = new HashSet<Guid>();
            var toInsert = new List<AnalyticsEvent>(events.Count);

            foreach (var element in events)
            {
                if (!AnalyticsEventPayloadParser.TryParse(element, _options, out var parsed, out _) || parsed is null)
                {
                    rejected++;
                    continue;
                }

                // 通过校验即计入 accepted（批内重复与数据库中已存在的 eventId 都按幂等成功处理）
                accepted++;
                if (!seenEventIds.Add(parsed.EventId))
                    continue;

                var source = TrafficSourceClassifier.Classify(
                    parsed.Referrer, parsed.Utm, siteHosts, client.Host);

                toInsert.Add(new AnalyticsEvent
                {
                    EventId = parsed.EventId,
                    EventType = parsed.EventType,
                    OccurredAt = now,
                    ClientAt = parsed.ClientAt,
                    ViewId = parsed.ViewId,
                    VisitorId = visitorId,
                    RouteName = parsed.RouteName,
                    TargetType = parsed.TargetType,
                    TargetId = parsed.TargetId,
                    TargetSlug = parsed.TargetSlug,
                    Path = parsed.Path,
                    SearchId = parsed.SearchId,
                    SourceType = source.SourceType,
                    SourceDetail = source.SourceDetail,
                    ReferrerHost = source.ReferrerHost,
                    ReferrerUrl = source.ReferrerUrl,
                    UtmSource = parsed.Utm.Source,
                    UtmMedium = parsed.Utm.Medium,
                    UtmCampaign = parsed.Utm.Campaign,
                    UtmTerm = parsed.Utm.Term,
                    UtmContent = parsed.Utm.Content,
                    DeviceType = userAgent.DeviceType,
                    Browser = userAgent.Browser,
                    Os = userAgent.Os,
                    IsBot = userAgent.IsBot,
                    IpAddress = ipAddress,
                    Country = geo?.Country,
                    Region = geo?.Region,
                    City = geo?.City,
                    DwellMs = parsed.DwellMs,
                    MaxScrollPercent = parsed.MaxScrollPercent,
                    Properties = parsed.Properties.Count == 0
                        ? null
                        : JsonSerializer.Serialize(parsed.Properties),
                });
            }

            if (toInsert.Count > 0)
                await _events.InsertIgnoringDuplicatesAsync(toInsert, cancellationToken);

            return new AnalyticsCollectResultDto(accepted, rejected);
        }
    }
}
