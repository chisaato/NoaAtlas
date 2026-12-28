using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class SignupPoliciesAndWorkspaceScopedKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. 先新增新列，以便在删除旧列前无损迁移存量数据
            migrationBuilder.AddColumn<string>(
                name: "local_registration_policy",
                schema: "issues",
                table: "instance_settings",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "Disabled");

            migrationBuilder.AddColumn<string>(
                name: "oidc_signup_policy",
                schema: "issues",
                table: "instance_settings",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "Disabled");

            migrationBuilder.AddColumn<Guid>(
                name: "workspace_id",
                schema: "issues",
                table: "tasks",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "workspace_id",
                schema: "issues",
                table: "task_key_aliases",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // 2. 平滑迁移 instance_settings 与回填 tasks / task_key_aliases 的 workspace_id
            migrationBuilder.Sql(
                """
                UPDATE issues.instance_settings
                SET local_registration_policy = CASE WHEN allow_local_registration THEN 'Open' ELSE 'Disabled' END,
                    oidc_signup_policy = CASE WHEN allow_oidc_create_user THEN 'Open' ELSE 'Disabled' END,
                    provider_policies_json = COALESCE(
                        (
                            SELECT jsonb_object_agg(
                                kv.key,
                                jsonb_build_object(
                                    'signupPolicyOverride',
                                    CASE
                                        WHEN (kv.value ->> 'allowCreateUserOverride') = 'false' THEN to_jsonb('Disabled'::text)
                                        WHEN (kv.value ->> 'allowCreateUserOverride') = 'true' AND COALESCE((kv.value ->> 'requireInvite')::boolean, false) THEN to_jsonb('InviteOnly'::text)
                                        WHEN (kv.value ->> 'allowCreateUserOverride') = 'true' THEN to_jsonb('Open'::text)
                                        WHEN COALESCE((kv.value ->> 'requireInvite')::boolean, false) THEN to_jsonb('InviteOnly'::text)
                                        ELSE 'null'::jsonb
                                    END,
                                    'allowedGroups',
                                    COALESCE(kv.value -> 'allowedGroups', '[]'::jsonb)
                                )
                            )
                            FROM jsonb_each(COALESCE(provider_policies_json, '{}'::jsonb)) AS kv(key, value)
                        ),
                        '{}'::jsonb
                    );

                UPDATE issues.tasks t
                SET workspace_id = p.workspace_id
                FROM issues.projects p
                WHERE t.project_id = p.id;

                UPDATE issues.task_key_aliases a
                SET workspace_id = t.workspace_id
                FROM issues.tasks t
                WHERE a.task_id = t.id;
                """);

            // 3. 删除旧外键、旧全局唯一索引与旧列
            migrationBuilder.DropForeignKey(
                name: "fk_instance_settings_workspaces_default_shared_workspace_id",
                schema: "issues",
                table: "instance_settings");

            migrationBuilder.DropIndex(
                name: "ix_tasks_short_key",
                schema: "issues",
                table: "tasks");

            migrationBuilder.DropPrimaryKey(
                name: "pk_task_key_aliases",
                schema: "issues",
                table: "task_key_aliases");

            migrationBuilder.DropIndex(
                name: "ix_projects_key_prefix",
                schema: "issues",
                table: "projects");

            migrationBuilder.DropIndex(
                name: "ix_instance_settings_default_shared_workspace_id",
                schema: "issues",
                table: "instance_settings");

            migrationBuilder.DropColumn(
                name: "allow_local_registration",
                schema: "issues",
                table: "instance_settings");

            migrationBuilder.DropColumn(
                name: "allow_oidc_create_user",
                schema: "issues",
                table: "instance_settings");

            migrationBuilder.DropColumn(
                name: "default_role",
                schema: "issues",
                table: "instance_settings");

            migrationBuilder.DropColumn(
                name: "default_shared_workspace_id",
                schema: "issues",
                table: "instance_settings");

            migrationBuilder.DropColumn(
                name: "workspace_onboarding_mode",
                schema: "issues",
                table: "instance_settings");

            // 4. 建立 Workspace 级主键与联合唯一索引
            migrationBuilder.AddPrimaryKey(
                name: "pk_task_key_aliases",
                schema: "issues",
                table: "task_key_aliases",
                columns: new[] { "workspace_id", "old_key" });

            migrationBuilder.CreateIndex(
                name: "ix_tasks_workspace_id",
                schema: "issues",
                table: "tasks",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_tasks_workspace_id_short_key",
                schema: "issues",
                table: "tasks",
                columns: new[] { "workspace_id", "short_key" },
                unique: true,
                filter: "short_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_projects_workspace_id_key_prefix",
                schema: "issues",
                table: "projects",
                columns: new[] { "workspace_id", "key_prefix" },
                unique: true,
                filter: "key_prefix IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_tasks_workspace_id",
                schema: "issues",
                table: "tasks");

            migrationBuilder.DropIndex(
                name: "ix_tasks_workspace_id_short_key",
                schema: "issues",
                table: "tasks");

            migrationBuilder.DropPrimaryKey(
                name: "pk_task_key_aliases",
                schema: "issues",
                table: "task_key_aliases");

            migrationBuilder.DropIndex(
                name: "ix_projects_workspace_id_key_prefix",
                schema: "issues",
                table: "projects");

            migrationBuilder.DropColumn(
                name: "workspace_id",
                schema: "issues",
                table: "tasks");

            migrationBuilder.DropColumn(
                name: "workspace_id",
                schema: "issues",
                table: "task_key_aliases");

            migrationBuilder.DropColumn(
                name: "local_registration_policy",
                schema: "issues",
                table: "instance_settings");

            migrationBuilder.DropColumn(
                name: "oidc_signup_policy",
                schema: "issues",
                table: "instance_settings");

            migrationBuilder.AddColumn<bool>(
                name: "allow_local_registration",
                schema: "issues",
                table: "instance_settings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "allow_oidc_create_user",
                schema: "issues",
                table: "instance_settings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "default_role",
                schema: "issues",
                table: "instance_settings",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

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

            migrationBuilder.AddPrimaryKey(
                name: "pk_task_key_aliases",
                schema: "issues",
                table: "task_key_aliases",
                column: "old_key");

            migrationBuilder.CreateIndex(
                name: "ix_tasks_short_key",
                schema: "issues",
                table: "tasks",
                column: "short_key",
                unique: true,
                filter: "short_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_projects_key_prefix",
                schema: "issues",
                table: "projects",
                column: "key_prefix",
                unique: true,
                filter: "key_prefix IS NOT NULL");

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
    }
}
