using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InvitationsAndAdministration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "change_reason",
                schema: "komunidad",
                table: "memberships",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "system");

            migrationBuilder.AddColumn<long>(
                name: "sequence",
                schema: "komunidad",
                table: "memberships",
                type: "bigint",
                nullable: false,
                defaultValue: 0L)
                .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn);

            migrationBuilder.CreateTable(
                name: "invitations",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    recipient_ciphertext = table.Column<string>(type: "text", nullable: false),
                    recipient_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    target_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    role = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    issued_by = table.Column<Guid>(type: "uuid", nullable: false),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    purpose = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    notice_version = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    notice_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    accepted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_invitations", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_invitation_dates", "expires_at > issued_at AND expires_at <= issued_at + interval '7 days' AND (ends_at IS NULL OR ends_at > starts_at)");
                    table.CheckConstraint("ck_invitation_hashes", "token_hash ~ '^[0-9a-f]{64}$' AND recipient_hash ~ '^[0-9a-f]{64}$' AND notice_hash ~ '^[0-9a-f]{64}$'");
                    table.CheckConstraint("ck_invitation_officer_term", "role IN ('Owner', 'Resident', 'Guard') OR ends_at IS NOT NULL");
                    table.CheckConstraint("ck_invitation_purpose", "purpose IN ('onboarding', 'officer_turnover', 'role_change')");
                    table.CheckConstraint("ck_invitation_role", "role IN ('AssociationAdmin', 'Treasurer', 'BuildingAdministrator', 'AdminStaff', 'BoardMember', 'AuditCommittee', 'PropertyManager', 'DeveloperRepresentative', 'Owner', 'Resident', 'Guard')");
                    table.CheckConstraint("ck_invitation_status", "NOT (accepted_at IS NOT NULL AND revoked_at IS NOT NULL) AND (accepted_at IS NULL) = (accepted_by IS NULL)");
                    table.ForeignKey(
                        name: "FK_invitations_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "privacy_acknowledgments",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    notice_version = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    notice_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_privacy_acknowledgments", x => new { x.tenant_id, x.user_id, x.notice_version });
                    table.ForeignKey(
                        name: "FK_privacy_acknowledgments_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_memberships_tenant_id_sequence",
                schema: "komunidad",
                table: "memberships",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_invitations_tenant_id_recipient_hash_role",
                schema: "komunidad",
                table: "invitations",
                columns: new[] { "tenant_id", "recipient_hash", "role" },
                unique: true,
                filter: "accepted_at IS NULL AND revoked_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_invitations_tenant_id_sequence",
                schema: "komunidad",
                table: "invitations",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            using var stream = typeof(InvitationsAndAdministration).Assembly.GetManifestResourceStream(
                "Komunidad.Infrastructure.Persistence.InvitationsAndAdministration.sql")
                ?? throw new InvalidOperationException("Missing embedded invitation migration SQL.");
            using var reader = new System.IO.StreamReader(stream);
            migrationBuilder.Sql(reader.ReadToEnd());
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Enrollment and notice records must be retained. Use a reviewed forward migration or restore plan.");
        }
    }
}
