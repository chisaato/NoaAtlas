using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class UpgradeCoAuthorToMetadataAndAddProjectInstructions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "metadata",
                schema: "issues",
                table: "tasks",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'{}'::jsonb");

            migrationBuilder.AddColumn<string>(
                name: "metadata",
                schema: "issues",
                table: "task_activities",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'{}'::jsonb");

            migrationBuilder.AddColumn<string>(
                name: "agent_instructions",
                schema: "issues",
                table: "projects",
                type: "character varying(16000)",
                maxLength: 16000,
                nullable: true);

            // 无损回填既有 task_activities.co_author_type / co_author_name 到 metadata->'coAuthor'
            migrationBuilder.Sql(
                """
                UPDATE issues.task_activities
                SET metadata = jsonb_set(
                    COALESCE(metadata, '{}'::jsonb),
                    '{coAuthor}',
                    jsonb_strip_nulls(
                        jsonb_build_object(
                            'type', COALESCE(NULLIF(BTRIM(co_author_type), ''), 'Agent'),
                            'name', NULLIF(BTRIM(co_author_name), '')
                        )
                    ),
                    true
                )
                WHERE co_author_name IS NOT NULL AND BTRIM(co_author_name) <> '';
                """);

            migrationBuilder.DropColumn(
                name: "co_author_name",
                schema: "issues",
                table: "task_activities");

            migrationBuilder.DropColumn(
                name: "co_author_type",
                schema: "issues",
                table: "task_activities");

            migrationBuilder.CreateIndex(
                name: "ix_tasks_metadata_gin",
                schema: "issues",
                table: "tasks",
                column: "metadata")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_task_activities_metadata_gin",
                schema: "issues",
                table: "task_activities",
                column: "metadata")
                .Annotation("Npgsql:IndexMethod", "gin");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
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

            // 回滚时将 metadata->'coAuthor' 还原到旧列
            migrationBuilder.Sql(
                """
                UPDATE issues.task_activities
                SET co_author_type = LEFT(metadata->'coAuthor'->>'type', 32),
                    co_author_name = LEFT(metadata->'coAuthor'->>'name', 64)
                WHERE metadata ? 'coAuthor'
                  AND COALESCE(BTRIM(metadata->'coAuthor'->>'name'), '') <> '';
                """);

            migrationBuilder.DropIndex(
                name: "ix_tasks_metadata_gin",
                schema: "issues",
                table: "tasks");

            migrationBuilder.DropIndex(
                name: "ix_task_activities_metadata_gin",
                schema: "issues",
                table: "task_activities");

            migrationBuilder.DropColumn(
                name: "metadata",
                schema: "issues",
                table: "tasks");

            migrationBuilder.DropColumn(
                name: "metadata",
                schema: "issues",
                table: "task_activities");

            migrationBuilder.DropColumn(
                name: "agent_instructions",
                schema: "issues",
                table: "projects");
        }
    }
}
