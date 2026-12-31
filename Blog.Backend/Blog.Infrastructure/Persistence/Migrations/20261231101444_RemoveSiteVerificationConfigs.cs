using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Blog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RemoveSiteVerificationConfigs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 站长验证码功能已移除：清理旧配置行（含软删行），不再向公开页输出验证 meta。
            migrationBuilder.Sql("""
                DELETE FROM "SiteConfigs"
                WHERE "Key" IN ('SiteVerificationGoogle', 'SiteVerificationBing', 'SiteVerificationBaidu');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 数据清理不可逆：不恢复已删除的验证码配置（如需重新启用请重新填写）。
        }
    }
}
