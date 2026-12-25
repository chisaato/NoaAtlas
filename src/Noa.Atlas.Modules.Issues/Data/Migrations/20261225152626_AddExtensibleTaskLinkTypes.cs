using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddExtensibleTaskLinkTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "task_link_types",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    outward_label = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    inward_label = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    semantics = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    enforce_acyclic = table.Column<bool>(type: "boolean", nullable: false),
                    is_system = table.Column<bool>(type: "boolean", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    color = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_task_link_types", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ux_task_link_types_key",
                schema: "issues",
                table: "task_link_types",
                column: "key",
                unique: true);

            // 幂等预置 4 条 standard-cn 默认关联类型（确保既有 task_links 无损回填）
            migrationBuilder.Sql(
                """
                INSERT INTO issues.task_link_types (
                    id, key, name, outward_label, inward_label, semantics, enforce_acyclic, is_system, is_enabled, color, sort_order, created_at, updated_at
                )
                VALUES
                    ('01900000-0000-7000-8000-000000000001', 'blocks', '阻塞', '阻塞', '依赖于（被阻塞）', 'Blocking', true, true, true, '#f59e0b', 10, NOW(), NOW()),
                    ('01900000-0000-7000-8000-000000000002', 'precedes', '先后顺序', '先于（前置）', '后于（后续）', 'Directed', true, false, true, '#3b82f6', 20, NOW(), NOW()),
                    ('01900000-0000-7000-8000-000000000003', 'relates_to', '关联', '关联', '关联', 'Symmetric', false, true, true, '#64748b', 30, NOW(), NOW()),
                    ('01900000-0000-7000-8000-000000000004', 'duplicates', '重复', '重复于', '被重复', 'Duplicate', false, true, true, '#8b5cf6', 40, NOW(), NOW())
                ON CONFLICT (key) DO NOTHING;
                """);

            migrationBuilder.AddColumn<Guid>(
                name: "link_type_definition_id",
                schema: "issues",
                table: "task_links",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE issues.task_links tl
                SET link_type_definition_id = tlt.id
                FROM issues.task_link_types tlt
                WHERE tlt.key = CASE tl.link_type
                    WHEN 'Blocks' THEN 'blocks'
                    WHEN 'Duplicates' THEN 'duplicates'
                    ELSE 'relates_to'
                END;

                -- 去重历史可能存在的双向对称关联记录（保留 ctid 较小的一行）
                DELETE FROM issues.task_links a
                USING issues.task_links b, issues.task_link_types t
                WHERE a.link_type_definition_id = t.id
                  AND b.link_type_definition_id = t.id
                  AND t.semantics = 'Symmetric'
                  AND a.source_task_id = b.target_task_id
                  AND a.target_task_id = b.source_task_id
                  AND a.ctid > b.ctid;
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "link_type_definition_id",
                schema: "issues",
                table: "task_links",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.DropPrimaryKey(
                name: "pk_task_links",
                schema: "issues",
                table: "task_links");

            migrationBuilder.DropIndex(
                name: "ix_task_links_target_task_id_link_type",
                schema: "issues",
                table: "task_links");

            migrationBuilder.AddPrimaryKey(
                name: "pk_task_links",
                schema: "issues",
                table: "task_links",
                columns: new[] { "source_task_id", "target_task_id", "link_type_definition_id" });

            migrationBuilder.CreateIndex(
                name: "ix_task_links_link_type_definition_id",
                schema: "issues",
                table: "task_links",
                column: "link_type_definition_id");

            migrationBuilder.CreateIndex(
                name: "ix_task_links_target_task_id_link_type_definition_id",
                schema: "issues",
                table: "task_links",
                columns: new[] { "target_task_id", "link_type_definition_id" });

            migrationBuilder.AddForeignKey(
                name: "fk_task_links_task_link_types_link_type_definition_id",
                schema: "issues",
                table: "task_links",
                column: "link_type_definition_id",
                principalSchema: "issues",
                principalTable: "task_link_types",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_task_links_task_link_types_link_type_definition_id",
                schema: "issues",
                table: "task_links");

            migrationBuilder.DropTable(
                name: "task_link_types",
                schema: "issues");

            migrationBuilder.DropPrimaryKey(
                name: "pk_task_links",
                schema: "issues",
                table: "task_links");

            migrationBuilder.DropIndex(
                name: "ix_task_links_link_type_definition_id",
                schema: "issues",
                table: "task_links");

            migrationBuilder.DropIndex(
                name: "ix_task_links_target_task_id_link_type_definition_id",
                schema: "issues",
                table: "task_links");

            migrationBuilder.DropColumn(
                name: "link_type_definition_id",
                schema: "issues",
                table: "task_links");

            // 回滚旧主键前去重可能因多种 Directed 语义边折叠到同一 link_type 造成的冲突
            migrationBuilder.Sql(
                """
                DELETE FROM issues.task_links a
                USING issues.task_links b
                WHERE a.source_task_id = b.source_task_id
                  AND a.target_task_id = b.target_task_id
                  AND a.link_type = b.link_type
                  AND a.ctid > b.ctid;
                """);

            migrationBuilder.AddPrimaryKey(
                name: "pk_task_links",
                schema: "issues",
                table: "task_links",
                columns: new[] { "source_task_id", "target_task_id", "link_type" });

            migrationBuilder.CreateIndex(
                name: "ix_task_links_target_task_id_link_type",
                schema: "issues",
                table: "task_links",
                columns: new[] { "target_task_id", "link_type" });
        }
    }
}
