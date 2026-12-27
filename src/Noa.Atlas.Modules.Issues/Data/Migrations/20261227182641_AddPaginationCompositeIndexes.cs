using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPaginationCompositeIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_task_activities_task_id_created_at",
                schema: "issues",
                table: "task_activities");

            migrationBuilder.CreateIndex(
                name: "ix_tasks_project_id_updated_at_id",
                schema: "issues",
                table: "tasks",
                columns: new[] { "project_id", "updated_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_tasks_updated_at_id",
                schema: "issues",
                table: "tasks",
                columns: new[] { "updated_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_task_activities_task_id_created_at_id",
                schema: "issues",
                table: "task_activities",
                columns: new[] { "task_id", "created_at", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_tasks_project_id_updated_at_id",
                schema: "issues",
                table: "tasks");

            migrationBuilder.DropIndex(
                name: "ix_tasks_updated_at_id",
                schema: "issues",
                table: "tasks");

            migrationBuilder.DropIndex(
                name: "ix_task_activities_task_id_created_at_id",
                schema: "issues",
                table: "task_activities");

            migrationBuilder.CreateIndex(
                name: "ix_task_activities_task_id_created_at",
                schema: "issues",
                table: "task_activities",
                columns: new[] { "task_id", "created_at" });
        }
    }
}
