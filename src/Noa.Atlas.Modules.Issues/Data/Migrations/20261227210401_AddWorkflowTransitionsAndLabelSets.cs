using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkflowTransitionsAndLabelSets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. 新增工作流流转表与标签集表，以及 workspaces / projects / task_labels（先可空）新列
            migrationBuilder.AddColumn<Guid>(
                name: "default_workflow_id",
                schema: "issues",
                table: "workspaces",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "label_set_id",
                schema: "issues",
                table: "projects",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "label_set_id",
                schema: "issues",
                table: "task_labels",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "label_sets",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    description = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    is_default = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_label_sets", x => x.id);
                    table.ForeignKey(
                        name: "fk_label_sets_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "issues",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workflow_transitions",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workflow_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_state_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_state_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workflow_transitions", x => x.id);
                    table.CheckConstraint("ck_workflow_transitions_not_self", "from_state_id <> to_state_id");
                    table.ForeignKey(
                        name: "fk_workflow_transitions_workflow_states_from_state_id",
                        column: x => x.from_state_id,
                        principalSchema: "issues",
                        principalTable: "workflow_states",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_workflow_transitions_workflow_states_to_state_id",
                        column: x => x.to_state_id,
                        principalSchema: "issues",
                        principalTable: "workflow_states",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_workflow_transitions_workflows_workflow_id",
                        column: x => x.workflow_id,
                        principalSchema: "issues",
                        principalTable: "workflows",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            // 2. 平滑回填存量数据：每个已有工作空间创建默认标签集，归拢工作区级标签与项目专属标签
            migrationBuilder.Sql(
                """
                DO $$
                DECLARE
                    ws RECORD;
                    proj RECORD;
                    default_set_id uuid;
                    proj_set_id uuid;
                    set_name text;
                BEGIN
                    FOR ws IN SELECT id FROM issues.workspaces LOOP
                        SELECT id INTO default_set_id
                        FROM issues.label_sets
                        WHERE workspace_id = ws.id AND is_default = TRUE
                        LIMIT 1;

                        IF default_set_id IS NULL THEN
                            default_set_id := gen_random_uuid();
                            INSERT INTO issues.label_sets (id, workspace_id, name, description, is_default, created_at, updated_at)
                            VALUES (default_set_id, ws.id, '默认标签集', '工作区默认标签集（含类型互斥组与常用分诊标签）', TRUE, now(), now());
                        END IF;

                        UPDATE issues.task_labels
                        SET label_set_id = default_set_id
                        WHERE workspace_id = ws.id AND project_id IS NULL AND label_set_id IS NULL;
                    END LOOP;

                    FOR proj IN
                        SELECT DISTINCT p.id, p.workspace_id, p.name
                        FROM issues.task_labels tl
                        INNER JOIN issues.projects p ON p.id = tl.project_id
                        WHERE tl.project_id IS NOT NULL
                    LOOP
                        proj_set_id := gen_random_uuid();
                        set_name := left(proj.name, 48) || ' 标签集 (' || left(proj.id::text, 8) || ')';

                        INSERT INTO issues.label_sets (id, workspace_id, name, description, is_default, created_at, updated_at)
                        VALUES (proj_set_id, proj.workspace_id, set_name, '由存量项目专属标签自动迁移生成的标签集', FALSE, now(), now());

                        UPDATE issues.projects
                        SET label_set_id = proj_set_id
                        WHERE id = proj.id AND label_set_id IS NULL;

                        UPDATE issues.task_labels
                        SET label_set_id = proj_set_id
                        WHERE project_id = proj.id AND label_set_id IS NULL;
                    END LOOP;
                END $$;
                """);

            // 3. 将 task_labels.label_set_id 转为 NOT NULL，移除旧索引与 project_id 列，建立新索引与外键
            migrationBuilder.AlterColumn<Guid>(
                name: "label_set_id",
                schema: "issues",
                table: "task_labels",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.Sql("DROP INDEX IF EXISTS issues.ux_task_labels_workspace_name;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS issues.ux_task_labels_project_name;");

            migrationBuilder.DropForeignKey(
                name: "fk_task_labels_projects_project_id",
                schema: "issues",
                table: "task_labels");

            migrationBuilder.DropIndex(
                name: "ix_task_labels_project_id",
                schema: "issues",
                table: "task_labels");

            migrationBuilder.DropColumn(
                name: "project_id",
                schema: "issues",
                table: "task_labels");

            migrationBuilder.CreateIndex(
                name: "ix_workspaces_default_workflow_id",
                schema: "issues",
                table: "workspaces",
                column: "default_workflow_id");

            migrationBuilder.CreateIndex(
                name: "ix_task_labels_label_set_id",
                schema: "issues",
                table: "task_labels",
                column: "label_set_id");

            migrationBuilder.CreateIndex(
                name: "ix_projects_label_set_id",
                schema: "issues",
                table: "projects",
                column: "label_set_id");

            migrationBuilder.CreateIndex(
                name: "ix_label_sets_workspace_id",
                schema: "issues",
                table: "label_sets",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_workflow_transitions_from_state_id",
                schema: "issues",
                table: "workflow_transitions",
                column: "from_state_id");

            migrationBuilder.CreateIndex(
                name: "ix_workflow_transitions_to_state_id",
                schema: "issues",
                table: "workflow_transitions",
                column: "to_state_id");

            migrationBuilder.CreateIndex(
                name: "ix_workflow_transitions_workflow_id_from_state_id_to_state_id",
                schema: "issues",
                table: "workflow_transitions",
                columns: new[] { "workflow_id", "from_state_id", "to_state_id" },
                unique: true);

            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX ux_label_sets_workspace_name
                ON issues.label_sets (workspace_id, lower(name));
                """);

            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX ux_label_sets_workspace_default
                ON issues.label_sets (workspace_id)
                WHERE is_default = TRUE;
                """);

            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX ux_task_labels_set_name
                ON issues.task_labels (label_set_id, lower(name));
                """);

            migrationBuilder.AddForeignKey(
                name: "fk_projects_label_sets_label_set_id",
                schema: "issues",
                table: "projects",
                column: "label_set_id",
                principalSchema: "issues",
                principalTable: "label_sets",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_task_labels_label_sets_label_set_id",
                schema: "issues",
                table: "task_labels",
                column: "label_set_id",
                principalSchema: "issues",
                principalTable: "label_sets",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_workspaces_workflows_default_workflow_id",
                schema: "issues",
                table: "workspaces",
                column: "default_workflow_id",
                principalSchema: "issues",
                principalTable: "workflows",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS issues.ux_task_labels_set_name;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS issues.ux_label_sets_workspace_default;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS issues.ux_label_sets_workspace_name;");

            migrationBuilder.DropForeignKey(
                name: "fk_projects_label_sets_label_set_id",
                schema: "issues",
                table: "projects");

            migrationBuilder.DropForeignKey(
                name: "fk_task_labels_label_sets_label_set_id",
                schema: "issues",
                table: "task_labels");

            migrationBuilder.DropForeignKey(
                name: "fk_workspaces_workflows_default_workflow_id",
                schema: "issues",
                table: "workspaces");

            migrationBuilder.DropTable(
                name: "label_sets",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "workflow_transitions",
                schema: "issues");

            migrationBuilder.DropIndex(
                name: "ix_workspaces_default_workflow_id",
                schema: "issues",
                table: "workspaces");

            migrationBuilder.DropIndex(
                name: "ix_task_labels_label_set_id",
                schema: "issues",
                table: "task_labels");

            migrationBuilder.DropIndex(
                name: "ix_projects_label_set_id",
                schema: "issues",
                table: "projects");

            migrationBuilder.DropColumn(
                name: "default_workflow_id",
                schema: "issues",
                table: "workspaces");

            migrationBuilder.DropColumn(
                name: "label_set_id",
                schema: "issues",
                table: "task_labels");

            migrationBuilder.DropColumn(
                name: "label_set_id",
                schema: "issues",
                table: "projects");

            migrationBuilder.AddColumn<Guid>(
                name: "project_id",
                schema: "issues",
                table: "task_labels",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_task_labels_project_id",
                schema: "issues",
                table: "task_labels",
                column: "project_id");

            migrationBuilder.AddForeignKey(
                name: "fk_task_labels_projects_project_id",
                schema: "issues",
                table: "task_labels",
                column: "project_id",
                principalSchema: "issues",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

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
    }
}
