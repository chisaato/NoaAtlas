using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddStarMapSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "starmap_snapshots",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cycle_id = table.Column<Guid>(type: "uuid", nullable: true),
                    principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_instance_admin = table.Column<bool>(type: "boolean", nullable: false),
                    window_days = table.Column<int>(type: "integer", nullable: false),
                    include_closed = table.Column<bool>(type: "boolean", nullable: false),
                    max_nodes = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: true),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_accessed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_starmap_snapshots", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_starmap_snapshots_last_accessed_at",
                schema: "issues",
                table: "starmap_snapshots",
                column: "last_accessed_at");

            migrationBuilder.CreateIndex(
                name: "ix_starmap_snapshots_scope_key",
                schema: "issues",
                table: "starmap_snapshots",
                column: "scope_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_starmap_snapshots_status",
                schema: "issues",
                table: "starmap_snapshots",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_starmap_snapshots_workspace_id",
                schema: "issues",
                table: "starmap_snapshots",
                column: "workspace_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "starmap_snapshots",
                schema: "issues");
        }
    }
}
