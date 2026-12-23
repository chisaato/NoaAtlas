using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCliAuthRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cli_auth_requests",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code_challenge = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    code_challenge_method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    state = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    redirect_uri = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    client_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    approved_by_principal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    denied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    exchange_code_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    exchange_code_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    exchange_code_consumed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cli_auth_requests", x => x.id);
                    table.ForeignKey(
                        name: "fk_cli_auth_requests_principals_approved_by_principal_id",
                        column: x => x.approved_by_principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_cli_auth_requests_approved_by_principal_id",
                schema: "issues",
                table: "cli_auth_requests",
                column: "approved_by_principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_cli_auth_requests_exchange_code_hash",
                schema: "issues",
                table: "cli_auth_requests",
                column: "exchange_code_hash",
                unique: true,
                filter: "exchange_code_hash IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cli_auth_requests_expires_at",
                schema: "issues",
                table: "cli_auth_requests",
                column: "expires_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cli_auth_requests",
                schema: "issues");
        }
    }
}
