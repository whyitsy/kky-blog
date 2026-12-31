using Blog.Application.Services.Analytics;
using Blog.Application.Services.Auth;
using Blog.Application.Services.Author;
using Blog.Application.Services.Category;
using Blog.Application.Services.Collection;
using Blog.Application.Services.Dashboard;
using Blog.Application.Services.Post;
using Blog.Application.Services.Ops;
using Blog.Application.Services.Seo;
using Blog.Application.Services.Site;
using Blog.Application.Services.Tag;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.Application
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddApplication(this IServiceCollection services)
        {
            services.AddScoped<IPostService, PostService>();
            services.AddScoped<ICategoryService, CategoryService>();
            services.AddScoped<ITagService, TagService>();
            services.AddScoped<ISiteService, SiteService>();
            services.AddScoped<IAuthorService, AuthorService>();
            services.AddScoped<IAuthService, AuthService>();
            services.AddScoped<IExternalAuthService, ExternalAuthService>();
            services.AddScoped<IUserService, UserService>();
            services.AddScoped<ICollectionService, CollectionService>();
            services.AddScoped<ISeoService, SeoService>();
            services.AddScoped<ISeoBackfillService, SeoBackfillService>();

            // 第一方匿名分析：采集、后台聚合查询、保留清理
            services.AddScoped<IAnalyticsCollectService, AnalyticsCollectService>();
            services.AddScoped<IAnalyticsAdminService, AnalyticsAdminService>();
            services.AddScoped<IDashboardService, DashboardService>();
            services.AddScoped<AnalyticsRetentionService>();
            services.AddScoped<OpsRetentionService>();

            return services;
        }
    }
}
