using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Blog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAnalyticsViewCountApplied : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ViewCountApplied",
                table: "AnalyticsEvents",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_AnalyticsEvents_EventType_TargetType_ViewCountApplied",
                table: "AnalyticsEvents",
                columns: new[] { "EventType", "TargetType", "ViewCountApplied" },
                filter: "\"ViewCountApplied\" = false AND \"EventType\" = 'page_view' AND \"TargetType\" = 'post'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AnalyticsEvents_EventType_TargetType_ViewCountApplied",
                table: "AnalyticsEvents");

            migrationBuilder.DropColumn(
                name: "ViewCountApplied",
                table: "AnalyticsEvents");
        }
    }
}
