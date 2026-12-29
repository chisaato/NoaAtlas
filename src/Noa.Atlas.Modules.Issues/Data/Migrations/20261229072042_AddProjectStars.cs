using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectStars : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "project_stars",
                schema: "issues",
                columns: table => new
                {
                    principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_project_stars", x => new { x.principal_id, x.project_id });
                    table.ForeignKey(
                        name: "fk_project_stars_principals_principal_id",
                        column: x => x.principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_project_stars_projects_project_id",
                        column: x => x.project_id,
                        principalSchema: "issues",
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_project_stars_principal_id_created_at",
                schema: "issues",
                table: "project_stars",
                columns: new[] { "principal_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_project_stars_project_id",
                schema: "issues",
                table: "project_stars",
                column: "project_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "project_stars",
                schema: "issues");
        }
    }
}
