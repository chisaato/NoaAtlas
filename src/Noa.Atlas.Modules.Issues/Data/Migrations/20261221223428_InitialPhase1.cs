using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialPhase1 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "issues");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:ltree", ",,");

            migrationBuilder.CreateTable(
                name: "principals",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    display_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_principals", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "workflows",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    description = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    strict_transitions = table.Column<bool>(type: "boolean", nullable: false),
                    is_system = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workflows", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "acl_entries",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    resource_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    resource_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_acl_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_acl_entries_principals_principal_id",
                        column: x => x.principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "api_tokens",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    token_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    token_prefix = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_api_tokens", x => x.id);
                    table.ForeignKey(
                        name: "fk_api_tokens_principals_principal_id",
                        column: x => x.principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "cycles",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    goal = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cycles", x => x.id);
                    table.ForeignKey(
                        name: "fk_cycles_principals_owner_principal_id",
                        column: x => x.owner_principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "groups",
                schema: "issues",
                columns: table => new
                {
                    principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_groups", x => x.principal_id);
                    table.ForeignKey(
                        name: "fk_groups_principals_principal_id",
                        column: x => x.principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "saved_views",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    jql = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    display_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    column_axis = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    swimlane_axis = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    density = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    is_pinned = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_saved_views", x => x.id);
                    table.ForeignKey(
                        name: "fk_saved_views_principals_owner_principal_id",
                        column: x => x.owner_principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "users",
                schema: "issues",
                columns: table => new
                {
                    principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    username = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    email = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    avatar_url = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_users", x => x.principal_id);
                    table.ForeignKey(
                        name: "fk_users_principals_principal_id",
                        column: x => x.principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "projects",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    path = table.Column<string>(type: "ltree", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    key_prefix = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    seq_counter = table.Column<int>(type: "integer", nullable: false),
                    workflow_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_implicit = table.Column<bool>(type: "boolean", nullable: false),
                    visibility = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    owner_principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_projects", x => x.id);
                    table.ForeignKey(
                        name: "fk_projects_principals_owner_principal_id",
                        column: x => x.owner_principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_projects_projects_parent_id",
                        column: x => x.parent_id,
                        principalSchema: "issues",
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_projects_workflows_workflow_id",
                        column: x => x.workflow_id,
                        principalSchema: "issues",
                        principalTable: "workflows",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "workflow_states",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workflow_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    category = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    color = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_default = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workflow_states", x => x.id);
                    table.ForeignKey(
                        name: "fk_workflow_states_workflows_workflow_id",
                        column: x => x.workflow_id,
                        principalSchema: "issues",
                        principalTable: "workflows",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "group_members",
                schema: "issues",
                columns: table => new
                {
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    member_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_group_members", x => new { x.group_id, x.member_id });
                    table.CheckConstraint("ck_group_members_not_self", "group_id <> member_id");
                    table.ForeignKey(
                        name: "fk_group_members_groups_group_id",
                        column: x => x.group_id,
                        principalSchema: "issues",
                        principalTable: "groups",
                        principalColumn: "principal_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_group_members_principals_member_id",
                        column: x => x.member_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tasks",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    namespace_project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seq_num = table.Column<int>(type: "integer", nullable: false),
                    short_key = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    parent_task_id = table.Column<Guid>(type: "uuid", nullable: true),
                    state_id = table.Column<Guid>(type: "uuid", nullable: false),
                    resolution = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    description_md = table.Column<string>(type: "text", nullable: true),
                    emoji = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    priority = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    sort_order = table.Column<double>(type: "double precision", nullable: false),
                    assignee_principal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    creator_principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tasks", x => x.id);
                    table.ForeignKey(
                        name: "fk_tasks_principals_assignee_principal_id",
                        column: x => x.assignee_principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_tasks_principals_creator_principal_id",
                        column: x => x.creator_principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tasks_projects_namespace_project_id",
                        column: x => x.namespace_project_id,
                        principalSchema: "issues",
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tasks_projects_project_id",
                        column: x => x.project_id,
                        principalSchema: "issues",
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_tasks_tasks_parent_task_id",
                        column: x => x.parent_task_id,
                        principalSchema: "issues",
                        principalTable: "tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_tasks_workflow_states_state_id",
                        column: x => x.state_id,
                        principalSchema: "issues",
                        principalTable: "workflow_states",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cycle_tasks",
                schema: "issues",
                columns: table => new
                {
                    cycle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    task_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sort_order = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cycle_tasks", x => new { x.cycle_id, x.task_id });
                    table.ForeignKey(
                        name: "fk_cycle_tasks_cycles_cycle_id",
                        column: x => x.cycle_id,
                        principalSchema: "issues",
                        principalTable: "cycles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_cycle_tasks_tasks_task_id",
                        column: x => x.task_id,
                        principalSchema: "issues",
                        principalTable: "tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "project_tasks",
                schema: "issues",
                columns: table => new
                {
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    task_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_project_tasks", x => new { x.project_id, x.task_id });
                    table.ForeignKey(
                        name: "fk_project_tasks_projects_project_id",
                        column: x => x.project_id,
                        principalSchema: "issues",
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_project_tasks_tasks_task_id",
                        column: x => x.task_id,
                        principalSchema: "issues",
                        principalTable: "tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "task_activities",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    task_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    field = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    old_value = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    new_value = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    detail_md = table.Column<string>(type: "text", nullable: true),
                    is_agent_summary = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_task_activities", x => x.id);
                    table.ForeignKey(
                        name: "fk_task_activities_principals_actor_principal_id",
                        column: x => x.actor_principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_task_activities_tasks_task_id",
                        column: x => x.task_id,
                        principalSchema: "issues",
                        principalTable: "tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "task_key_aliases",
                schema: "issues",
                columns: table => new
                {
                    old_key = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    task_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_task_key_aliases", x => x.old_key);
                    table.ForeignKey(
                        name: "fk_task_key_aliases_tasks_task_id",
                        column: x => x.task_id,
                        principalSchema: "issues",
                        principalTable: "tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "task_links",
                schema: "issues",
                columns: table => new
                {
                    source_task_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_task_id = table.Column<Guid>(type: "uuid", nullable: false),
                    link_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_task_links", x => new { x.source_task_id, x.target_task_id, x.link_type });
                    table.CheckConstraint("ck_task_links_not_self", "source_task_id <> target_task_id");
                    table.ForeignKey(
                        name: "fk_task_links_tasks_source_task_id",
                        column: x => x.source_task_id,
                        principalSchema: "issues",
                        principalTable: "tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_task_links_tasks_target_task_id",
                        column: x => x.target_task_id,
                        principalSchema: "issues",
                        principalTable: "tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_acl_entries_principal_id_resource_type_resource_id",
                schema: "issues",
                table: "acl_entries",
                columns: new[] { "principal_id", "resource_type", "resource_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_acl_entries_resource_type_resource_id",
                schema: "issues",
                table: "acl_entries",
                columns: new[] { "resource_type", "resource_id" });

            migrationBuilder.CreateIndex(
                name: "ix_api_tokens_principal_id",
                schema: "issues",
                table: "api_tokens",
                column: "principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_api_tokens_token_hash",
                schema: "issues",
                table: "api_tokens",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cycle_tasks_task_id",
                schema: "issues",
                table: "cycle_tasks",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "ix_cycles_owner_principal_id",
                schema: "issues",
                table: "cycles",
                column: "owner_principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_group_members_member_id",
                schema: "issues",
                table: "group_members",
                column: "member_id");

            migrationBuilder.CreateIndex(
                name: "ix_project_tasks_task_id",
                schema: "issues",
                table: "project_tasks",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "ix_projects_key_prefix",
                schema: "issues",
                table: "projects",
                column: "key_prefix",
                unique: true,
                filter: "key_prefix IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_projects_owner_principal_id",
                schema: "issues",
                table: "projects",
                column: "owner_principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_projects_parent_id",
                schema: "issues",
                table: "projects",
                column: "parent_id");

            migrationBuilder.CreateIndex(
                name: "ix_projects_path",
                schema: "issues",
                table: "projects",
                column: "path")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_projects_workflow_id",
                schema: "issues",
                table: "projects",
                column: "workflow_id");

            migrationBuilder.CreateIndex(
                name: "ix_saved_views_owner_principal_id_sort_order",
                schema: "issues",
                table: "saved_views",
                columns: new[] { "owner_principal_id", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "ix_task_activities_actor_principal_id",
                schema: "issues",
                table: "task_activities",
                column: "actor_principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_task_activities_task_id_created_at",
                schema: "issues",
                table: "task_activities",
                columns: new[] { "task_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_task_key_aliases_task_id",
                schema: "issues",
                table: "task_key_aliases",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "ix_task_links_target_task_id_link_type",
                schema: "issues",
                table: "task_links",
                columns: new[] { "target_task_id", "link_type" });

            migrationBuilder.CreateIndex(
                name: "ix_tasks_assignee_principal_id",
                schema: "issues",
                table: "tasks",
                column: "assignee_principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_tasks_creator_principal_id",
                schema: "issues",
                table: "tasks",
                column: "creator_principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_tasks_namespace_project_id_seq_num",
                schema: "issues",
                table: "tasks",
                columns: new[] { "namespace_project_id", "seq_num" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tasks_number",
                schema: "issues",
                table: "tasks",
                column: "number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tasks_parent_task_id",
                schema: "issues",
                table: "tasks",
                column: "parent_task_id");

            migrationBuilder.CreateIndex(
                name: "ix_tasks_project_id_state_id_sort_order",
                schema: "issues",
                table: "tasks",
                columns: new[] { "project_id", "state_id", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "ix_tasks_short_key",
                schema: "issues",
                table: "tasks",
                column: "short_key",
                unique: true,
                filter: "short_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_tasks_state_id",
                schema: "issues",
                table: "tasks",
                column: "state_id");

            migrationBuilder.CreateIndex(
                name: "ix_users_email",
                schema: "issues",
                table: "users",
                column: "email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_users_username",
                schema: "issues",
                table: "users",
                column: "username",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workflow_states_workflow_id_sort_order",
                schema: "issues",
                table: "workflow_states",
                columns: new[] { "workflow_id", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "ix_workflows_key",
                schema: "issues",
                table: "workflows",
                column: "key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "acl_entries",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "api_tokens",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "cycle_tasks",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "group_members",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "project_tasks",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "saved_views",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "task_activities",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "task_key_aliases",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "task_links",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "users",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "cycles",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "groups",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "tasks",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "projects",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "workflow_states",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "principals",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "workflows",
                schema: "issues");
        }
    }
}
