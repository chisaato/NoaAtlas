using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveWorkspaceSlug : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_workspaces_slug",
                schema: "issues",
                table: "workspaces");

            migrationBuilder.DropColumn(
                name: "slug",
                schema: "issues",
                table: "workspaces");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "slug",
                schema: "issues",
                table: "workspaces",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            // 回滚时先为存量多工作区填充唯一 slug，避免建唯一索引撞约束
            migrationBuilder.Sql("UPDATE issues.workspaces SET slug = replace(id::text, '-', '') WHERE slug = '';");

            migrationBuilder.CreateIndex(
                name: "ix_workspaces_slug",
                schema: "issues",
                table: "workspaces",
                column: "slug",
                unique: true);
        }
    }
}
