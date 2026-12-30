using System.Reflection;
using Blog.Application.Common;
using Blog.Application.Services.Dashboard;
using Blog.Application.Services.Post;
using Blog.Domain.Entities;
using Blog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Blog.Tests.Unit;

/// <summary>
/// 文章级 SEO 字段清理与 Phase 3 运维数据结构的结构性护栏：
/// 防止旧字段/旧统计/NotAvailable 占位被无意加回。
/// </summary>
public sealed class SeoCleanupAndOpsPhase3ContractTests
{
    private static BlogDbContext NewModelOnlyContext() => new(new DbContextOptionsBuilder<BlogDbContext>()
        .UseNpgsql("Host=model-only;Database=model-only;Username=x;Password=x")
        .Options);

    [Fact]
    public void 文章级SEO字段已从实体_DTO_EF模型与FieldLimits移除()
    {
        foreach (var propertyName in new[] { "SeoTitle", "MetaDescription", "OgImage" })
        {
            Assert.Null(typeof(Post).GetProperty(propertyName));
            Assert.Null(typeof(CreatePostRequest).GetProperty(propertyName));
            Assert.Null(typeof(UpdatePostRequest).GetProperty(propertyName));
            Assert.Null(typeof(PostDetailDto).GetProperty(propertyName));
        }

        var fieldLimitNames = typeof(FieldLimits)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => f.Name)
            .ToArray();
        Assert.DoesNotContain("PostSeoTitle", fieldLimitNames);
        Assert.DoesNotContain("PostMetaDescription", fieldLimitNames);
        Assert.DoesNotContain("PostOgImage", fieldLimitNames);

        using var db = NewModelOnlyContext();
        var postEntity = db.Model.FindEntityType(typeof(Post));
        Assert.NotNull(postEntity);
        foreach (var propertyName in new[] { "SeoTitle", "MetaDescription", "OgImage" })
            Assert.Null(postEntity!.FindProperty(propertyName));
        Assert.NotNull(postEntity!.FindProperty("Slug"));
    }

    [Fact]
    public void SEO审计与看板DTO符合清理后结构()
    {
        var seoPostAuditProperties = typeof(SeoPostAuditDto).GetProperties()
            .Select(p => p.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(new[] { "FallbackSlug", "FallbackSlugCount", "PublishedCount" }, seoPostAuditProperties);
        Assert.NotNull(typeof(DashboardSeoDto).GetProperty("SeoRouteEvents"));
        Assert.NotNull(typeof(SeoRouteEventsDto).GetProperty("RetentionDays"));

        var opsPropertyNames = typeof(DashboardOpsDto).GetProperties().Select(p => p.Name).ToArray();
        Assert.DoesNotContain("NotAvailable", opsPropertyNames);
        foreach (var propertyName in new[]
                 {
                     "Pipeline", "Accounts", "ExternalLogins", "AuthorLinks",
                     "RequestMetrics", "SecurityEvents", "SeoRouteEvents", "AuditLogs", "Sources",
                 })
        {
            Assert.Contains(propertyName, opsPropertyNames);
        }

        foreach (var propertyName in new[] { "RequestMetrics", "SecurityEvents", "SeoRouteEvents", "AuditLogs" })
        {
            var property = typeof(OpsSourcesDto).GetProperty(propertyName);
            Assert.NotNull(property);
            Assert.Equal(typeof(bool), property!.PropertyType);
        }
        Assert.Equal(typeof(string), typeof(OpsSourcesDto).GetProperty("Phase")!.PropertyType);

        using var db = NewModelOnlyContext();
        Assert.NotNull(db.Model.FindEntityType(typeof(RequestMetric)));
        Assert.NotNull(db.Model.FindEntityType(typeof(SecurityEvent)));
        Assert.NotNull(db.Model.FindEntityType(typeof(SeoRouteEvent)));
        Assert.NotNull(db.Model.FindEntityType(typeof(AuditLog)));
    }
}

