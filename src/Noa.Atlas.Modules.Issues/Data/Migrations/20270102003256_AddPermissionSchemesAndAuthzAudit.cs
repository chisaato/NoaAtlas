using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPermissionSchemesAndAuthzAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "default_permission_scheme_id",
                schema: "issues",
                table: "workspaces",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "permission_scheme_id",
                schema: "issues",
                table: "projects",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "created_at",
                schema: "issues",
                table: "groups",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<string>(
                name: "description",
                schema: "issues",
                table: "groups",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "workspace_id",
                schema: "issues",
                table: "groups",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "authz_audit_events",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_principal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    target_type = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    summary_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "{}"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_authz_audit_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_authz_audit_events_principals_actor_principal_id",
                        column: x => x.actor_principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_authz_audit_events_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "issues",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "permission_schemes",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: true),
                    key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    description = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    is_system = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    is_default = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permission_schemes", x => x.id);
                    table.ForeignKey(
                        name: "fk_permission_schemes_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "issues",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "project_permission_overrides",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    permission_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    effect = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    reason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    updated_by_principal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_project_permission_overrides", x => x.id);
                    table.ForeignKey(
                        name: "fk_project_permission_overrides_principals_principal_id",
                        column: x => x.principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_project_permission_overrides_principals_updated_by_principa~",
                        column: x => x.updated_by_principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_project_permission_overrides_projects_project_id",
                        column: x => x.project_id,
                        principalSchema: "issues",
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "permission_scheme_rules",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    permission_scheme_id = table.Column<Guid>(type: "uuid", nullable: false),
                    permission_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    subject_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    subject_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    subject_principal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    effect = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permission_scheme_rules", x => x.id);
                    table.ForeignKey(
                        name: "fk_permission_scheme_rules_permission_schemes_permission_schem~",
                        column: x => x.permission_scheme_id,
                        principalSchema: "issues",
                        principalTable: "permission_schemes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_permission_scheme_rules_principals_subject_principal_id",
                        column: x => x.subject_principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_workspaces_default_permission_scheme_id",
                schema: "issues",
                table: "workspaces",
                column: "default_permission_scheme_id");

            migrationBuilder.CreateIndex(
                name: "ix_projects_permission_scheme_id",
                schema: "issues",
                table: "projects",
                column: "permission_scheme_id");

            migrationBuilder.CreateIndex(
                name: "ix_groups_workspace_id_name",
                schema: "issues",
                table: "groups",
                columns: new[] { "workspace_id", "name" },
                unique: true,
                filter: "workspace_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_authz_audit_events_actor_principal_id",
                schema: "issues",
                table: "authz_audit_events",
                column: "actor_principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_authz_audit_events_workspace_id_created_at",
                schema: "issues",
                table: "authz_audit_events",
                columns: new[] { "workspace_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_permission_scheme_rules_permission_scheme_id_permission_key",
                schema: "issues",
                table: "permission_scheme_rules",
                columns: new[] { "permission_scheme_id", "permission_key" });

            migrationBuilder.CreateIndex(
                name: "ix_permission_scheme_rules_subject_principal_id",
                schema: "issues",
                table: "permission_scheme_rules",
                column: "subject_principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_permission_schemes_key_system",
                schema: "issues",
                table: "permission_schemes",
                column: "key",
                unique: true,
                filter: "workspace_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_permission_schemes_workspace_id_name",
                schema: "issues",
                table: "permission_schemes",
                columns: new[] { "workspace_id", "name" },
                unique: true,
                filter: "workspace_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_project_permission_overrides_principal_id",
                schema: "issues",
                table: "project_permission_overrides",
                column: "principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_project_permission_overrides_project_id_principal_id_permis~",
                schema: "issues",
                table: "project_permission_overrides",
                columns: new[] { "project_id", "principal_id", "permission_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_project_permission_overrides_updated_by_principal_id",
                schema: "issues",
                table: "project_permission_overrides",
                column: "updated_by_principal_id");

            migrationBuilder.AddForeignKey(
                name: "fk_groups_workspaces_workspace_id",
                schema: "issues",
                table: "groups",
                column: "workspace_id",
                principalSchema: "issues",
                principalTable: "workspaces",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_projects_permission_schemes_permission_scheme_id",
                schema: "issues",
                table: "projects",
                column: "permission_scheme_id",
                principalSchema: "issues",
                principalTable: "permission_schemes",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_workspaces_permission_schemes_default_permission_scheme_id",
                schema: "issues",
                table: "workspaces",
                column: "default_permission_scheme_id",
                principalSchema: "issues",
                principalTable: "permission_schemes",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_groups_workspaces_workspace_id",
                schema: "issues",
                table: "groups");

            migrationBuilder.DropForeignKey(
                name: "fk_projects_permission_schemes_permission_scheme_id",
                schema: "issues",
                table: "projects");

            migrationBuilder.DropForeignKey(
                name: "fk_workspaces_permission_schemes_default_permission_scheme_id",
                schema: "issues",
                table: "workspaces");

            migrationBuilder.DropTable(
                name: "authz_audit_events",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "permission_scheme_rules",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "project_permission_overrides",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "permission_schemes",
                schema: "issues");

            migrationBuilder.DropIndex(
                name: "ix_workspaces_default_permission_scheme_id",
                schema: "issues",
                table: "workspaces");

            migrationBuilder.DropIndex(
                name: "ix_projects_permission_scheme_id",
                schema: "issues",
                table: "projects");

            migrationBuilder.DropIndex(
                name: "ix_groups_workspace_id_name",
                schema: "issues",
                table: "groups");

            migrationBuilder.DropColumn(
                name: "default_permission_scheme_id",
                schema: "issues",
                table: "workspaces");

            migrationBuilder.DropColumn(
                name: "permission_scheme_id",
                schema: "issues",
                table: "projects");

            migrationBuilder.DropColumn(
                name: "created_at",
                schema: "issues",
                table: "groups");

            migrationBuilder.DropColumn(
                name: "description",
                schema: "issues",
                table: "groups");

            migrationBuilder.DropColumn(
                name: "workspace_id",
                schema: "issues",
                table: "groups");
        }
    }
}
