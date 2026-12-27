using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCoAuthorAttribution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "co_author_name",
                schema: "issues",
                table: "task_activities",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "co_author_type",
                schema: "issues",
                table: "task_activities",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "co_author_name",
                schema: "issues",
                table: "cli_auth_requests",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "co_author_name",
                schema: "issues",
                table: "task_activities");

            migrationBuilder.DropColumn(
                name: "co_author_type",
                schema: "issues",
                table: "task_activities");

            migrationBuilder.DropColumn(
                name: "co_author_name",
                schema: "issues",
                table: "cli_auth_requests");
        }
    }
}
