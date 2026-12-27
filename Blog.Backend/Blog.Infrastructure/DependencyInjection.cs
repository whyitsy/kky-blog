using Blog.Application.Interfaces;
using Blog.Application.Services.Auth;
using Blog.Application.Services.Seo;
using Blog.Domain.IRepository;
using Blog.Infrastructure.Caching;
using Blog.Infrastructure.Diagnostics;
using Blog.Infrastructure.Files;
using Blog.Infrastructure.Images;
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

            // 读侧查询仓储
            services.AddScoped<IPostQueryRepository, PostQueryRepository>();
            services.AddScoped<ICategoryQueryRepository, TaxonomyQueryRepository>();
            services.AddScoped<ITagQueryRepository, TaxonomyQueryRepository>();
            services.AddScoped<ISiteQueryRepository, SiteQueryRepository>();
            services.AddScoped<ICollectionQueryRepository, CollectionQueryRepository>();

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
    }
}
