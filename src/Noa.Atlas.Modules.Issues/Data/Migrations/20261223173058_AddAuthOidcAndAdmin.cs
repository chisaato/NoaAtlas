using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noa.Atlas.Modules.Issues.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAuthOidcAndAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_users_email",
                schema: "issues",
                table: "users");

            migrationBuilder.AlterColumn<string>(
                name: "email",
                schema: "issues",
                table: "users",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(255)",
                oldMaxLength: 255);

            migrationBuilder.AddColumn<bool>(
                name: "is_disabled",
                schema: "issues",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "is_instance_admin",
                schema: "issues",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "password_hash",
                schema: "issues",
                table: "users",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "updated_at",
                schema: "issues",
                table: "users",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.CreateTable(
                name: "external_identities",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    issuer = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    subject = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    email = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    display_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    avatar_url = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    linked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_login_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_external_identities", x => x.id);
                    table.ForeignKey(
                        name: "fk_external_identities_principals_principal_id",
                        column: x => x.principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "instance_settings",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    allow_local_registration = table.Column<bool>(type: "boolean", nullable: false),
                    allow_oidc_create_user = table.Column<bool>(type: "boolean", nullable: false),
                    default_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    provider_policies_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "{}"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by_principal_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_instance_settings", x => x.id);
                    table.CheckConstraint("ck_instance_settings_singleton", "id = 1");
                    table.ForeignKey(
                        name: "fk_instance_settings_principals_updated_by_principal_id",
                        column: x => x.updated_by_principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "invite_codes",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    code_prefix = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    note = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    max_uses = table.Column<int>(type: "integer", nullable: false),
                    used_count = table.Column<int>(type: "integer", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_by_principal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invite_codes", x => x.id);
                    table.CheckConstraint("ck_invite_codes_max_uses", "max_uses >= 1");
                    table.ForeignKey(
                        name: "fk_invite_codes_principals_created_by_principal_id",
                        column: x => x.created_by_principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "oidc_auth_states",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    state_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    provider_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    flow = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    code_verifier = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    nonce = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    return_url = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    expected_principal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    consumed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_oidc_auth_states", x => x.id);
                    table.ForeignKey(
                        name: "fk_oidc_auth_states_principals_expected_principal_id",
                        column: x => x.expected_principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pending_link_tickets",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    ticket_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    provider_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    issuer = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    subject = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    email = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    display_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    avatar_url = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    groups_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "[]"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    consumed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pending_link_tickets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "refresh_tokens",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    family_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    family_created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    consumed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    replaced_by_token_id = table.Column<Guid>(type: "uuid", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoke_reason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    user_agent = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    ip_address = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_refresh_tokens", x => x.id);
                    table.ForeignKey(
                        name: "fk_refresh_tokens_principals_principal_id",
                        column: x => x.principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "oidc_exchange_codes",
                schema: "issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    outcome_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    principal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pending_link_ticket_id = table.Column<Guid>(type: "uuid", nullable: true),
                    provider_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    return_url = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    consumed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_oidc_exchange_codes", x => x.id);
                    table.ForeignKey(
                        name: "fk_oidc_exchange_codes_pending_link_tickets_pending_link_ticke~",
                        column: x => x.pending_link_ticket_id,
                        principalSchema: "issues",
                        principalTable: "pending_link_tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_oidc_exchange_codes_principals_principal_id",
                        column: x => x.principal_id,
                        principalSchema: "issues",
                        principalTable: "principals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_users_email",
                schema: "issues",
                table: "users",
                column: "email",
                unique: true,
                filter: "email IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_external_identities_issuer_subject",
                schema: "issues",
                table: "external_identities",
                columns: new[] { "issuer", "subject" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_external_identities_principal_id",
                schema: "issues",
                table: "external_identities",
                column: "principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_instance_settings_updated_by_principal_id",
                schema: "issues",
                table: "instance_settings",
                column: "updated_by_principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_invite_codes_code_hash",
                schema: "issues",
                table: "invite_codes",
                column: "code_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_invite_codes_created_by_principal_id",
                schema: "issues",
                table: "invite_codes",
                column: "created_by_principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_oidc_auth_states_expected_principal_id",
                schema: "issues",
                table: "oidc_auth_states",
                column: "expected_principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_oidc_auth_states_expires_at",
                schema: "issues",
                table: "oidc_auth_states",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "ix_oidc_auth_states_state_hash",
                schema: "issues",
                table: "oidc_auth_states",
                column: "state_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_oidc_exchange_codes_code_hash",
                schema: "issues",
                table: "oidc_exchange_codes",
                column: "code_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_oidc_exchange_codes_expires_at",
                schema: "issues",
                table: "oidc_exchange_codes",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "ix_oidc_exchange_codes_pending_link_ticket_id",
                schema: "issues",
                table: "oidc_exchange_codes",
                column: "pending_link_ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_oidc_exchange_codes_principal_id",
                schema: "issues",
                table: "oidc_exchange_codes",
                column: "principal_id");

            migrationBuilder.CreateIndex(
                name: "ix_pending_link_tickets_expires_at",
                schema: "issues",
                table: "pending_link_tickets",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "ix_pending_link_tickets_ticket_hash",
                schema: "issues",
                table: "pending_link_tickets",
                column: "ticket_hash",
                unique: true,
                filter: "ticket_hash IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_refresh_tokens_family_id",
                schema: "issues",
                table: "refresh_tokens",
                column: "family_id");

            migrationBuilder.CreateIndex(
                name: "ix_refresh_tokens_principal_id_revoked_at",
                schema: "issues",
                table: "refresh_tokens",
                columns: new[] { "principal_id", "revoked_at" });

            migrationBuilder.CreateIndex(
                name: "ix_refresh_tokens_token_hash",
                schema: "issues",
                table: "refresh_tokens",
                column: "token_hash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "external_identities",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "instance_settings",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "invite_codes",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "oidc_auth_states",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "oidc_exchange_codes",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "refresh_tokens",
                schema: "issues");

            migrationBuilder.DropTable(
                name: "pending_link_tickets",
                schema: "issues");

            migrationBuilder.DropIndex(
                name: "ix_users_email",
                schema: "issues",
                table: "users");

            migrationBuilder.DropColumn(
                name: "is_disabled",
                schema: "issues",
                table: "users");

            migrationBuilder.DropColumn(
                name: "is_instance_admin",
                schema: "issues",
                table: "users");

            migrationBuilder.DropColumn(
                name: "password_hash",
                schema: "issues",
                table: "users");

            migrationBuilder.DropColumn(
                name: "updated_at",
                schema: "issues",
                table: "users");

            migrationBuilder.AlterColumn<string>(
                name: "email",
                schema: "issues",
                table: "users",
                type: "character varying(255)",
                maxLength: 255,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(255)",
                oldMaxLength: 255,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_users_email",
                schema: "issues",
                table: "users",
                column: "email",
                unique: true);
        }
    }
}
