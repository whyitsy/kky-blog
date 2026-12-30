using Blog.Application.Interfaces;
using Blog.Application.Services.Analytics;
using Blog.Application.Services.Auth;
using Blog.Application.Services.Seo;
using Blog.Domain.IRepository;
using Blog.Infrastructure.Analytics;
using Blog.Infrastructure.Caching;
using Blog.Infrastructure.Diagnostics;
using Blog.Infrastructure.Files;
using Blog.Infrastructure.Images;
using Blog.Infrastructure.Ops;
using Blog.Infrastructure.Persistence;
using Blog.Infrastructure.Persistence.Interceptors;
using Blog.Infrastructure.Persistence.Repositories;
using Blog.Infrastructure.RateLimiting;
using Blog.Infrastructure.Security;
using Blog.Infrastructure.Security.ExternalAuth;
using Blog.Infrastructure.Seo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using System.Text;

namespace Blog.Infrastructure
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddScoped<SlowQueryInterceptor>();
            services.AddDbContext<BlogDbContext>((sp, options) =>
            {
                options.UseNpgsql(configuration.GetConnectionString("DefaultConnection"));
                options.AddInterceptors(sp.GetRequiredService<SlowQueryInterceptor>());
            });
            services.AddScoped<IUnitOfWork, UnitOfWork>();

            // 写侧仓储
            services.AddScoped<IAuthorRepository, AuthorRepository>();
            services.AddScoped<IPostRepository, PostRepository>();
            services.AddScoped<ICategoryRepository, CategoryRepository>();
            services.AddScoped<ITagRepository, TagRepository>();
            services.AddScoped<ISiteConfigRepository, SiteConfigRepository>();
            services.AddScoped<ISocialLinkRepository, SocialLinkRepository>();
            services.AddScoped<IUserRepository, UserRepository>();
            services.AddScoped<IExternalLoginRepository, ExternalLoginRepository>();
            services.AddScoped<ICollectionRepository, CollectionRepository>();
            services.AddScoped<IAnalyticsEventRepository, AnalyticsEventRepository>();

            // 读侧查询仓储
            services.AddScoped<IPostQueryRepository, PostQueryRepository>();
            services.AddScoped<ICategoryQueryRepository, TaxonomyQueryRepository>();
            services.AddScoped<ITagQueryRepository, TaxonomyQueryRepository>();
            services.AddScoped<ISiteQueryRepository, SiteQueryRepository>();
            services.AddScoped<ICollectionQueryRepository, CollectionQueryRepository>();
            services.AddScoped<IAnalyticsQueryRepository, AnalyticsQueryRepository>();
            services.AddScoped<IDashboardQueryRepository, DashboardQueryRepository>();
            services.AddScoped<IOpsQueryRepository, OpsQueryRepository>();
            services.AddScoped<IOpsRetentionStore, OpsRetentionStore>();

            // Phase 3 运维与安全数据源写入（请求指标 / 安全事件 / SSR 路由事件 / 操作审计）
            services.AddScoped<IRequestMetricsRecorder, RequestMetricsRecorder>();
            services.AddScoped<ISeoRouteEventRecorder, SeoRouteEventRecorder>();
            services.AddScoped<ISecurityEventRecorder, SecurityEventRecorder>();
            services.AddScoped<IAuditLogRecorder, AuditLogRecorder>();

            // ---------------------------------------------------------------- 匿名分析
            // 时间抽象：保留清理与访客回退派生按站点时区计算自然日，测试可替换。
            services.AddSingleton<TimeProvider>(TimeProvider.System);

            // 配置对象单例；Normalize 在启动期校验时区；缺少 HMAC 密钥时生成进程级随机密钥并告警
            // （不阻断博客启动；仅影响无 Cookie 回退 ID 在重启之间的一致性）。
            services.AddSingleton(sp =>
            {
                var options = configuration.GetSection(AnalyticsOptions.SectionName).Get<AnalyticsOptions>()
                              ?? new AnalyticsOptions();
                options.Normalize();
                if (Encoding.UTF8.GetByteCount(options.VisitorHashSecret) < 32)
                {
                    var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Analytics");
                    logger.LogWarning(
                        "Analytics:VisitorHashSecret 未配置或不足 32 字节，已生成本次进程使用的随机密钥；" +
                        "无 Cookie 回退访客 ID 会在重启后变化。生产请设置环境变量 Analytics__VisitorHashSecret（.env: ANALYTICS_VISITOR_HASH_SECRET）。");
                    options.VisitorHashSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                }
                return options;
            });
            services.AddSingleton<VisitorIdGenerator>();
            services.AddScoped<IClientInfo, ClientInfo>();
            services.AddSingleton<IIpGeoLocator>(sp => CreateGeoLocator(sp, configuration));
            services.AddHostedService<AnalyticsRetentionHostedService>();
            services.AddScoped<PostViewCountMaterializer>();
            services.AddHostedService<PostViewCountHostedService>();

            // 缓存：Cache:Enabled 总开关 + Cache:Provider 选择 Memory / Redis
            services.Configure<CacheOptions>(configuration.GetSection(CacheOptions.SectionName));
            services.AddMemoryCache();
            services.AddSingleton<MemoryCacheService>();
            services.AddSingleton<RedisCacheService>();
            services.AddSingleton<ICacheService>(sp =>
            {
                var options = configuration.GetSection(CacheOptions.SectionName).Get<CacheOptions>() ?? new CacheOptions();
                if (!options.Enabled)
                    return new NullCacheService();

                return options.Provider.Equals("Redis", StringComparison.OrdinalIgnoreCase)
                    ? sp.GetRequiredService<RedisCacheService>()
                    : sp.GetRequiredService<MemoryCacheService>();
            });

            // 文件存储（本地磁盘，/api/files 独立接口对外）
            services.Configure<FileStorageOptions>(configuration.GetSection(FileStorageOptions.SectionName));
            // 上传图片转 WebP（节省传输流量）。无状态，单例即可。
            services.Configure<ImageOptimizationOptions>(configuration.GetSection(ImageOptimizationOptions.SectionName));
            services.AddSingleton<IImageOptimizer, ImageSharpOptimizer>();
            services.AddSingleton<IFileStorageService, LocalFileStorageService>();

            // 令牌桶限流：Redis 分布式桶 + 内存降级桶（规则见 appsettings RateLimit 节）
            services.Configure<RateLimitOptions>(configuration.GetSection(RateLimitOptions.SectionName));
            // SSR 内部只读调用令牌（B11）：只有令牌匹配的公开 GET/HEAD 才免除按 IP 限流。
            // 生产由环境变量 Ssr__InternalToken（.env: SSR_INTERNAL_TOKEN）注入；未配置时不启用豁免。
            services.Configure<SsrOptions>(configuration.GetSection(SsrOptions.SectionName));
            services.AddSingleton<RedisTokenBucketLimiter>();
            services.AddSingleton<InMemoryTokenBucketLimiter>();

            // ---------------------------------------------------------------- 认证与安全
            services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
            services.AddHttpContextAccessor();

            // 第三方登录：配置一次性绑定为单例；启用的 provider 缺凭据时启动期直接失败。
            var externalAuthOptions = configuration
                .GetSection(ExternalAuthOptions.SectionName)
                .Get<ExternalAuthOptions>() ?? new ExternalAuthOptions();
            externalAuthOptions.Validate();
            services.AddSingleton(externalAuthOptions);

            services.AddHttpClient("external-auth-github");
            services.AddHttpClient("external-auth-feishu");
            services.AddScoped<IExternalAuthProvider, GitHubAuthProvider>();
            services.AddScoped<IExternalAuthProvider, FeishuAuthProvider>();

            services.AddSingleton<IPasswordHasher>(_ => new Pbkdf2PasswordHasher());
            services.AddSingleton<ITokenService, JwtTokenService>();
            services.AddScoped<ICurrentUser, HttpCurrentUser>();

            // 构建版本信息（GET /api/version）。CI 用 --build-arg 把它写进
            // 镜像的 /app/version（ENV），这里读环境变量；取不到时回退到程序集元数据。
            services.AddSingleton(sp => new BuildInfoProvider(new BuildInfoOptions
            {
                Version = configuration[BuildInfoOptions.VersionVar] ?? string.Empty,
                Commit = configuration[BuildInfoOptions.CommitVar] ?? string.Empty,
                BuiltAt = configuration[BuildInfoOptions.BuiltAtVar] ?? string.Empty,
            }));

            // 认证路径的账号读取（带缓存）：CurrentUserResolutionMiddleware 每个带 token 的请求
            // 都要读一次账号，只为校验存在性 / IsActive / TokenVersion。
            // 缓存 5 分钟 + 写路径主动失效，见 ICurrentUserCache 的说明。
            services.AddScoped<ICurrentUserCache, CurrentUserCache>();

            // ---------------------------------------------------------------- SEO
            // 站点规范域名（Site:PublicBaseUrl）：不存数据库，生产由环境变量注入，
            // 启动校验见 Program.cs（缺失/非法直接失败，禁止生成 localhost 链接）。
            services.Configure<SiteOptions>(configuration.GetSection(SiteOptions.SectionName));

            // DeepSeek slug 生成：未配置 Key 时走确定性 fallback，不发起任何网络请求。
            services.Configure<DeepSeekOptions>(configuration.GetSection(DeepSeekOptions.SectionName));
            services.AddHttpClient(DeepSeekSlugGenerator.HttpClientName);
            services.AddScoped<ISlugGenerator, DeepSeekSlugGenerator>();

            // 多实例 + 无 Redis 属于危险配置：限流阈值会被放大到实例数倍。
            // 在启动期显式校验并直接失败，而不是运行期静默降级。
            DeploymentGuard.Validate(configuration);

            return services;
        }

        /// <summary>
        /// 离线 IP 地理库：按「配置/环境变量路径 → 应用目录 → 内容根目录」寻找 xdb。
        /// 找不到或加载失败时降级为空实现（不阻塞启动，地域字段为空），并给出启动日志提示。
        /// </summary>
        private static IIpGeoLocator CreateGeoLocator(IServiceProvider sp, IConfiguration configuration)
        {
            var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Analytics.Geo");
            var options = sp.GetRequiredService<AnalyticsOptions>();
            var envPath = Environment.GetEnvironmentVariable("IP2REGION_DB_PATH");
            var configuredPath = !string.IsNullOrWhiteSpace(envPath) ? envPath : options.Geo?.XdbPath;

            var baseDir = AppContext.BaseDirectory;
            var contentRoot = sp.GetService<IHostEnvironment>()?.ContentRootPath ?? string.Empty;

            var candidates = new List<string>();
            void AddCandidate(string? path)
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                if (!candidates.Contains(path, StringComparer.Ordinal)) candidates.Add(path);
            }

            if (!string.IsNullOrWhiteSpace(configuredPath))
            {
                AddCandidate(configuredPath);
                if (!Path.IsPathRooted(configuredPath))
                {
                    AddCandidate(Path.Combine(baseDir, configuredPath));
                    if (contentRoot.Length > 0)
                        AddCandidate(Path.Combine(contentRoot, configuredPath));
                }
            }

            AddCandidate(Path.Combine(baseDir, "ip2region", "ip2region_v4.xdb"));
            if (contentRoot.Length > 0)
                AddCandidate(Path.Combine(contentRoot, "ip2region", "ip2region_v4.xdb"));

            foreach (var candidate in candidates)
            {
                if (!File.Exists(candidate)) continue;
                try
                {
                    var locator = new Ip2RegionGeoLocator(candidate);
                    logger.LogInformation("离线 IP 地理库已加载：{Path}", candidate);
                    return locator;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "离线 IP 地理库加载失败：{Path}", candidate);
                }
            }

            logger.LogWarning(
                "未找到离线 IP 地理库 ip2region_v4.xdb，地域统计将为空；" +
                "可通过环境变量 IP2REGION_DB_PATH 或配置 Analytics:Geo:XdbPath 指定文件。");
            return NullIpGeoLocator.Instance;
        }
    }
}
