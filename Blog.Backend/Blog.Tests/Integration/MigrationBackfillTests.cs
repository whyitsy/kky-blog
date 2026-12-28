using Blog.Application.Common;
using Blog.Infrastructure.Persistence;
using Blog.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Blog.Tests.Integration;

/// <summary>
/// 迁移补测：在**带存量数据**的独立临时库上，先迁移到上一版本、插入旧数据，
/// 再应用新迁移，验证：
///   - Posts/Categories/Tags 的存量行被回填为确定性 fallback slug（post-/category-/tag-{Id前12位hex}）；
///   - Slug 列被收紧为 NOT NULL；
///   - 唯一索引是过滤索引（<c>"IsDeleted" = false</c>），软删行不占用 slug；
///   - 活跃行重复 slug 被数据库拒绝；NULL 被拒绝。
///
/// 这正好对应裁定 A10「回填后直接收紧 NOT NULL/唯一约束」在自动迁移时对存量库的安全性。
/// 使用独立临时库，不影响其他测试或开发库，结束后删除。
/// </summary>
[Collection(BlogApiCollection.Name)]
public sealed class MigrationBackfillTests
{
    private const string PreviousMigration = "20261105192648_AddExternalLogins";

    [Fact]
    public async Task 迁移_已有数据_回填fallbackSlug_收紧NOT_NULL_过滤唯一索引()
    {
        var sourceConnection = BlogApiFactory.ResolveConnectionString();
        var adminBuilder = new NpgsqlConnectionStringBuilder(sourceConnection) { Database = "postgres" };
        var databaseName = $"blog_seo_mig_{Guid.NewGuid():N}"[..("blog_seo_mig_".Length + 12)];

        CreateDatabase(adminBuilder.ConnectionString, databaseName);

        var testBuilder = new NpgsqlConnectionStringBuilder(sourceConnection) { Database = databaseName };
        try
        {
            var options = new DbContextOptionsBuilder<BlogDbContext>()
                .UseNpgsql(testBuilder.ConnectionString)
                .Options;

            await using var db = new BlogDbContext(options);

            // 1) 只迁移到加入 SEO/slug 之前的版本
            var migrator = db.Database.GetService<IMigrator>();
            await migrator.MigrateAsync(PreviousMigration);

            // 2) 插入「存量数据」（旧 schema：没有 Slug/SEO 列）
            var post1 = Guid.NewGuid();
            var post2 = Guid.NewGuid();
            var softDeletedPost = Guid.NewGuid();
            var categoryId = Guid.NewGuid();
            var tagId = Guid.NewGuid();

            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Posts"
                    ("Id", "CreatedAt", "IsDeleted", "Version", "Title", "Content", "Summary",
                     "CoverImage", "ViewCount", "WordCount", "PublishedAt")
                VALUES
                    ({post1}, now(), false, 1, '存量文章一', '正文一', '摘要一', '', 0, 3, now()),
                    ({post2}, now(), false, 1, '存量文章二', '正文二', '摘要二', '', 0, 3, now()),
                    ({softDeletedPost}, now(), true, 1, '已软删文章', '正文', '摘要', '', 0, 2, NULL);
                """);

            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Categories" ("Id", "CreatedAt", "IsDeleted", "Version", "Name")
                VALUES ({categoryId}, now(), false, 1, '存量分类');
                """);

            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Tags" ("Id", "CreatedAt", "IsDeleted", "Version", "Name")
                VALUES ({tagId}, now(), false, 1, '存量标签');
                """);

            // 3) 应用新迁移（应能自动在存量数据上成功）
            await db.Database.MigrateAsync();

            // 4) 验证 fallback 回填（含软删行，保证 NOT NULL 能收紧）
            var posts = await db.Posts.IgnoreQueryFilters().AsNoTracking()
                .Select(p => new { p.Id, p.Slug })
                .ToListAsync();
            Assert.Equal(3, posts.Count);
            Assert.Equal(SlugRules.Fallback("post", post1), posts.Single(p => p.Id == post1).Slug);
            Assert.Equal(SlugRules.Fallback("post", post2), posts.Single(p => p.Id == post2).Slug);
            Assert.Equal(SlugRules.Fallback("post", softDeletedPost), posts.Single(p => p.Id == softDeletedPost).Slug);

            var category = await db.Categories.IgnoreQueryFilters().AsNoTracking().SingleAsync(c => c.Id == categoryId);
            Assert.Equal(SlugRules.Fallback("category", categoryId), category.Slug);

            var tag = await db.Tags.IgnoreQueryFilters().AsNoTracking().SingleAsync(t => t.Id == tagId);
            Assert.Equal(SlugRules.Fallback("tag", tagId), tag.Slug);

            // 5) 三个 Slug 列均已 NOT NULL
            var notNullColumns = await db.Database.SqlQuery<string>($"""
                SELECT table_name || '.' || column_name AS "Value"
                FROM information_schema.columns
                WHERE table_schema = 'public' AND column_name = 'Slug' AND is_nullable = 'NO'
                  AND table_name IN ('Posts', 'Categories', 'Tags')
                ORDER BY table_name
                """).ToListAsync();
            Assert.Equal(["Categories.Slug", "Posts.Slug", "Tags.Slug"], notNullColumns);

            // 6) 唯一索引是软删过滤索引
            var indexDefs = await db.Database.SqlQuery<string>($"""
                SELECT indexdef AS "Value"
                FROM pg_indexes
                WHERE schemaname = 'public' AND indexname = 'IX_Posts_Slug'
                """).ToListAsync();
            var indexDef = Assert.Single(indexDefs);
            Assert.Contains("UNIQUE", indexDef);
            Assert.Contains("IsDeleted", indexDef);

            // 7) 活跃行重复 slug → 数据库拒绝（唯一索引兜底，应用层检查之外的最后防线）
            var post1Slug = SlugRules.Fallback("post", post1);
            var duplicateActive = await CapturePostgresExceptionAsync(() => db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Posts"
                    ("Id", "CreatedAt", "IsDeleted", "Version", "Title", "Content", "Summary",
                     "CoverImage", "ViewCount", "WordCount", "Slug")
                VALUES
                    ({Guid.NewGuid()}, now(), false, 1, '重复 slug', '正文', '摘要', '', 0, 2, {post1Slug});
                """));
            Assert.NotNull(duplicateActive);
            Assert.Equal("23505", duplicateActive!.SqlState);

            // 8) 软删行可以复用同一个 slug（过滤唯一索引只约束活跃行）
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Posts"
                    ("Id", "CreatedAt", "IsDeleted", "Version", "Title", "Content", "Summary",
                     "CoverImage", "ViewCount", "WordCount", "Slug", "DeletedAt")
                VALUES
                    ({Guid.NewGuid()}, now(), true, 1, '软删复用 slug', '正文', '摘要', '', 0, 2, {post1Slug}, now());
                """);

            // 9) NULL slug 被 NOT NULL 拒绝
            var nullSlug = await CapturePostgresExceptionAsync(() => db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Posts"
                    ("Id", "CreatedAt", "IsDeleted", "Version", "Title", "Content", "Summary",
                     "CoverImage", "ViewCount", "WordCount", "Slug")
                VALUES
                    ({Guid.NewGuid()}, now(), false, 1, '空 slug', '正文', '摘要', '', 0, 2, {(string?)null});
                """));
            Assert.NotNull(nullSlug);
            Assert.Equal("23502", nullSlug!.SqlState);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            DropDatabase(adminBuilder.ConnectionString, databaseName);
        }
    }

    private static async Task<PostgresException?> CapturePostgresExceptionAsync(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception ex)
        {
            for (var current = ex; current is not null; current = current.InnerException)
            {
                if (current is PostgresException pg) return pg;
            }
            throw;
        }
    }

    private static void CreateDatabase(string adminConnectionString, string databaseName)
    {
        using var connection = new NpgsqlConnection(adminConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE \"{databaseName}\"";
        command.ExecuteNonQuery();
    }

    private static void DropDatabase(string adminConnectionString, string databaseName)
    {
        using var connection = new NpgsqlConnection(adminConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)";
        command.ExecuteNonQuery();
    }
}
