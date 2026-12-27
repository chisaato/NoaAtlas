using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class EvolveUserDefaultWorkspaceAndOnboardingPolicy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Expand：先新增目标列，保持旧 workspaces.is_default 供无损回填读取
            migrationBuilder.AddColumn<bool>(
                name: "is_default",
                schema: "issues",
                table: "workspace_members",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "default_shared_workspace_id",
                schema: "issues",
                table: "instance_settings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "workspace_onboarding_mode",
                schema: "issues",
                table: "instance_settings",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "SharedDefaultWorkspace");

            // 2. Backfill：回填实例默认共享空间与每个用户的唯一默认工作区
            migrationBuilder.Sql("""
                UPDATE issues.instance_settings
                SET default_shared_workspace_id = (
                    SELECT id
                    FROM issues.workspaces
                    ORDER BY is_default DESC, created_at ASC
                    LIMIT 1
                )
                WHERE id = 1 AND default_shared_workspace_id IS NULL;

                UPDATE issues.workspace_members wm
                SET is_default = true
                FROM issues.workspaces w
                WHERE wm.workspace_id = w.id
                  AND w.is_default = true
                  AND NOT EXISTS (
                      SELECT 1
                      FROM issues.workspace_members existing
                      WHERE existing.principal_id = wm.principal_id
                        AND existing.is_default = true
                  );

                WITH ranked AS (
                    SELECT
                        workspace_id,
                        principal_id,
                        ROW_NUMBER() OVER (PARTITION BY principal_id ORDER BY joined_at ASC, workspace_id ASC) AS rn
                    FROM issues.workspace_members wm
                    WHERE NOT EXISTS (
                        SELECT 1
                        FROM issues.workspace_members existing
                        WHERE existing.principal_id = wm.principal_id
                          AND existing.is_default = true
                    )
                )
                UPDATE issues.workspace_members wm
                SET is_default = true
                FROM ranked r
                WHERE wm.workspace_id = r.workspace_id
                  AND wm.principal_id = r.principal_id
                  AND r.rn = 1;
                """);

            // 3. Contract：删除旧列与索引，补齐新约束与外键（保留 ix_workspace_members_principal_id 全量查询索引）
            migrationBuilder.DropIndex(
                name: "ix_workspaces_is_default",
                schema: "issues",
                table: "workspaces");

            migrationBuilder.DropColumn(
                name: "is_default",
                schema: "issues",
                table: "workspaces");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_members_principal_default",
                schema: "issues",
                table: "workspace_members",
                column: "principal_id",
                unique: true,
                filter: "is_default = true");

            migrationBuilder.CreateIndex(
                name: "ix_instance_settings_default_shared_workspace_id",
                schema: "issues",
                table: "instance_settings",
                column: "default_shared_workspace_id");

            migrationBuilder.AddForeignKey(
                name: "fk_instance_settings_workspaces_default_shared_workspace_id",
                schema: "issues",
                table: "instance_settings",
                column: "default_shared_workspace_id",
                principalSchema: "issues",
                principalTable: "workspaces",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_instance_settings_workspaces_default_shared_workspace_id",
                schema: "issues",
                table: "instance_settings");

            migrationBuilder.DropIndex(
                name: "ix_workspace_members_principal_default",
                schema: "issues",
                table: "workspace_members");

            migrationBuilder.DropIndex(
                name: "ix_instance_settings_default_shared_workspace_id",
                schema: "issues",
                table: "instance_settings");

            migrationBuilder.DropColumn(
                name: "is_default",
                schema: "issues",
                table: "workspace_members");

            migrationBuilder.DropColumn(
                name: "default_shared_workspace_id",
                schema: "issues",
                table: "instance_settings");

            migrationBuilder.DropColumn(
                name: "workspace_onboarding_mode",
                schema: "issues",
                table: "instance_settings");

            migrationBuilder.AddColumn<bool>(
                name: "is_default",
                schema: "issues",
                table: "workspaces",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_workspaces_is_default",
                schema: "issues",
                table: "workspaces",
                column: "is_default",
                unique: true,
                filter: "is_default = true");
        }
    }
}
