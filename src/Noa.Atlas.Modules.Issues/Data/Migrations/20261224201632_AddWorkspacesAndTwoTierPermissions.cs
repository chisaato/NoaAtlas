using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkspacesAndTwoTierPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_workflows_key",
                schema: "issues",
                table: "workflows");

            migrationBuilder.AddColumn<Guid>(
                name: "workspace_id",
                schema: "issues",
                table: "workflows",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "workspace_id",
                schema: "issues",
                table: "saved_views",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "workspace_id",
                schema: "issues",
                table: "projects",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "workspace_id",
                schema: "issues",
                table: "cycles",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "workspaces",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    slug = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    description = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    is_default = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    owner_principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspaces", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspaces_principals_owner_principal_id",
                        column: x => x.owner_principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "workspace_members",
                schema: "issues",
                columns: table => new
                {
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    invited_by_principal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    joined_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_members", x => new { x.workspace_id, x.principal_id });
                    table.ForeignKey(
                        name: "fk_workspace_members_principals_invited_by_principal_id",
                        column: x => x.invited_by_principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_workspace_members_principals_principal_id",
                        column: x => x.principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_workspace_members_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "issues",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_workflows_key_system",
                schema: "issues",
                table: "workflows",
                column: "key",
                unique: true,
                filter: "workspace_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_workflows_workspace_id_key",
                schema: "issues",
                table: "workflows",
                columns: new[] { "workspace_id", "key" },
                unique: true,
                filter: "workspace_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_saved_views_workspace_id",
                schema: "issues",
                table: "saved_views",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_projects_workspace_id",
                schema: "issues",
                table: "projects",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_cycles_workspace_id",
                schema: "issues",
                table: "cycles",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_members_invited_by_principal_id",
                schema: "issues",
                table: "workspace_members",
                column: "invited_by_principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_members_principal_id",
                schema: "issues",
                table: "workspace_members",
                column: "principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspaces_is_default",
                schema: "issues",
                table: "workspaces",
                column: "is_default",
                unique: true,
                filter: "is_default = true");

            migrationBuilder.CreateIndex(
                name: "ix_workspaces_owner_principal_id",
                schema: "issues",
                table: "workspaces",
                column: "owner_principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspaces_slug",
                schema: "issues",
                table: "workspaces",
                column: "slug",
                unique: true);

            // 幂等无损回填既有主体与业务数据至默认 Workspace
            migrationBuilder.Sql(
                """
                DO $$
                DECLARE
                    v_owner_id uuid;
                    v_ws_id uuid;
                BEGIN
                    SELECT p.id INTO v_owner_id
                    FROM issues.principals p
                    LEFT JOIN issues.users u ON u.principal_id = p.id
                    WHERE p.type = 'User'
                    ORDER BY COALESCE(u.is_instance_admin, false) DESC, p.created_at ASC
                    LIMIT 1;

                    IF v_owner_id IS NOT NULL THEN
                        SELECT id INTO v_ws_id FROM issues.workspaces WHERE is_default = true LIMIT 1;
                        IF v_ws_id IS NULL THEN
                            v_ws_id := gen_random_uuid();
                            INSERT INTO issues.workspaces (id, slug, name, description, is_default, owner_principal_id, created_at, updated_at)
                            VALUES (v_ws_id, 'default', 'Default Workspace', '默认工作空间', true, v_owner_id, now(), now())
                            ON CONFLICT (slug) DO UPDATE SET is_default = true
                            RETURNING id INTO v_ws_id;
                        END IF;

                        INSERT INTO issues.workspace_members (workspace_id, principal_id, role, invited_by_principal_id, joined_at)
                        SELECT
                            v_ws_id,
                            p.id,
                            CASE WHEN p.id = v_owner_id OR COALESCE(u.is_instance_admin, false) THEN 'Owner' ELSE 'Member' END,
                            NULL,
                            COALESCE(p.created_at, now())
                        FROM issues.principals p
                        LEFT JOIN issues.users u ON u.principal_id = p.id
                        WHERE p.type = 'User'
                        ON CONFLICT (workspace_id, principal_id) DO NOTHING;

                        UPDATE issues.projects SET workspace_id = v_ws_id WHERE workspace_id IS NULL;
                        UPDATE issues.cycles SET workspace_id = v_ws_id WHERE workspace_id IS NULL;
                        UPDATE issues.saved_views SET workspace_id = v_ws_id WHERE workspace_id IS NULL;
                    END IF;
                END $$;
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "workspace_id",
                schema: "issues",
                table: "saved_views",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "workspace_id",
                schema: "issues",
                table: "projects",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "workspace_id",
                schema: "issues",
                table: "cycles",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "fk_cycles_workspaces_workspace_id",
                schema: "issues",
                table: "cycles",
                column: "workspace_id",
                principalSchema: "issues",
                principalTable: "workspaces",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_projects_workspaces_workspace_id",
                schema: "issues",
                table: "projects",
                column: "workspace_id",
                principalSchema: "issues",
                principalTable: "workspaces",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_saved_views_workspaces_workspace_id",
                schema: "issues",
                table: "saved_views",
                column: "workspace_id",
                principalSchema: "issues",
                principalTable: "workspaces",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_workflows_workspaces_workspace_id",
                schema: "issues",
                table: "workflows",
                column: "workspace_id",
                principalSchema: "issues",
                principalTable: "workspaces",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_cycles_workspaces_workspace_id",
                schema: "issues",
                table: "cycles");

            migrationBuilder.DropForeignKey(
                name: "fk_projects_workspaces_workspace_id",
                schema: "issues",
                table: "projects");

            migrationBuilder.DropForeignKey(
                name: "fk_saved_views_workspaces_workspace_id",
                schema: "issues",
                table: "saved_views");

            migrationBuilder.DropForeignKey(
                name: "fk_workflows_workspaces_workspace_id",
                schema: "issues",
                table: "workflows");

            migrationBuilder.DropTable(
                name: "workspace_members",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "workspaces",
                schema: "issues");

            migrationBuilder.DropIndex(
                name: "ix_workflows_key_system",
                schema: "issues",
                table: "workflows");

            migrationBuilder.DropIndex(
                name: "ix_workflows_workspace_id_key",
                schema: "issues",
                table: "workflows");

            migrationBuilder.DropIndex(
                name: "ix_saved_views_workspace_id",
                schema: "issues",
                table: "saved_views");

            migrationBuilder.DropIndex(
                name: "ix_projects_workspace_id",
                schema: "issues",
                table: "projects");

            migrationBuilder.DropIndex(
                name: "ix_cycles_workspace_id",
                schema: "issues",
                table: "cycles");

            migrationBuilder.DropColumn(
                name: "workspace_id",
                schema: "issues",
                table: "workflows");

            migrationBuilder.DropColumn(
                name: "workspace_id",
                schema: "issues",
                table: "saved_views");

            migrationBuilder.DropColumn(
                name: "workspace_id",
                schema: "issues",
                table: "projects");

            migrationBuilder.DropColumn(
                name: "workspace_id",
                schema: "issues",
                table: "cycles");

            migrationBuilder.CreateIndex(
                name: "ix_workflows_key",
                schema: "issues",
                table: "workflows",
                column: "key",
                unique: true);
        }
    }
}
