using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Blog.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Posts/Categories/Tags 增加 Slug（NOT NULL + 过滤唯一索引）与 Posts 的 SEO 字段。
    ///
    /// <para><b>为存量数据安全执行</b>（裁定 A10：回填后直接收紧约束，不保证旧版本回滚）：</para>
    /// <list type="number">
    ///   <item>先以**可空列**加列；</item>
    ///   <item>用 SQL 为已有行生成确定性 fallback slug（<c>post-/category-/tag-{Id 前 12 位 hex}</c>，
    ///         与 <c>SlugRules.Fallback</c>、C# <c>Guid.ToString("N")[..12]</c> 完全一致）；</item>
    ///   <item>再收紧为 NOT NULL；</item>
    ///   <item>最后建唯一过滤索引（<c>"IsDeleted" = false</c>，软删除后允许复用 slug）。</item>
    /// </list>
    /// <para>fallback 形态的 slug 由管理端 <c>POST /api/admin/seo/backfill-slugs</c> 用 DeepSeek 替换。</para>
    /// </summary>
    public partial class AddSeoSlugAndFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1) 可空列（SEO 列本来就可空）
            migrationBuilder.AddColumn<string>(
                name: "Slug",
                table: "Tags",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MetaDescription",
                table: "Posts",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OgImage",
                table: "Posts",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeoTitle",
                table: "Posts",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Slug",
                table: "Posts",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Slug",
                table: "Categories",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            // 2) 存量数据回填：确定性 fallback（uuid 文本去连字符后取前 12 位 hex，与 C# 生成规则一致）
            migrationBuilder.Sql("""
                UPDATE "Posts"
                SET "Slug" = 'post-' || left(replace("Id"::text, '-', ''), 12)
                WHERE "Slug" IS NULL OR "Slug" = '';

                UPDATE "Categories"
                SET "Slug" = 'category-' || left(replace("Id"::text, '-', ''), 12)
                WHERE "Slug" IS NULL OR "Slug" = '';

                UPDATE "Tags"
                SET "Slug" = 'tag-' || left(replace("Id"::text, '-', ''), 12)
                WHERE "Slug" IS NULL OR "Slug" = '';
                """);

            // 3) 收紧 NOT NULL
            migrationBuilder.AlterColumn<string>(
                name: "Slug",
                table: "Tags",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Slug",
                table: "Posts",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Slug",
                table: "Categories",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);

            // 4) 唯一过滤索引（软删除后允许复用 slug）
            migrationBuilder.CreateIndex(
                name: "IX_Tags_Slug",
                table: "Tags",
                column: "Slug",
                unique: true,
                filter: "\"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_Posts_Slug",
                table: "Posts",
                column: "Slug",
                unique: true,
                filter: "\"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_Categories_Slug",
                table: "Categories",
                column: "Slug",
                unique: true,
                filter: "\"IsDeleted\" = false");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tags_Slug",
                table: "Tags");

            migrationBuilder.DropIndex(
                name: "IX_Posts_Slug",
                table: "Posts");

            migrationBuilder.DropIndex(
                name: "IX_Categories_Slug",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "Slug",
                table: "Tags");

            migrationBuilder.DropColumn(
                name: "MetaDescription",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "OgImage",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "SeoTitle",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "Slug",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "Slug",
                table: "Categories");
        }
    }
}
