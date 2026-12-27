using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTaskLabelsAndGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "task_labels",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    color = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    description = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    group_key = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: true),
                    group_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_task_labels", x => x.id);
                    table.ForeignKey(
                        name: "fk_task_labels_projects_project_id",
                        column: x => x.project_id,
                        principalSchema: "issues",
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_task_labels_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "issues",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "task_item_labels",
                schema: "issues",
                columns: table => new
                {
                    task_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    label_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_task_item_labels", x => new { x.task_item_id, x.label_id });
                    table.ForeignKey(
                        name: "fk_task_item_labels_task_labels_label_id",
                        column: x => x.label_id,
                        principalSchema: "issues",
                        principalTable: "task_labels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_task_item_labels_tasks_task_item_id",
                        column: x => x.task_item_id,
                        principalSchema: "issues",
                        principalTable: "tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_task_item_labels_label_id_task_item_id",
                schema: "issues",
                table: "task_item_labels",
                columns: new[] { "label_id", "task_item_id" });

            migrationBuilder.CreateIndex(
                name: "ix_task_labels_project_id",
                schema: "issues",
                table: "task_labels",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_task_labels_workspace_id",
                schema: "issues",
                table: "task_labels",
                column: "workspace_id");

            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX ux_task_labels_workspace_name
                ON issues.task_labels (workspace_id, lower(name))
                WHERE project_id IS NULL;
                """);

            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX ux_task_labels_project_name
                ON issues.task_labels (project_id, lower(name))
                WHERE project_id IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS issues.ux_task_labels_project_name;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS issues.ux_task_labels_workspace_name;");

            migrationBuilder.DropTable(
                name: "task_item_labels",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "task_labels",
                schema: "issues");
        }
    }
}
