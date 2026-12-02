using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeveloperBuyerEnrollment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_invitations_tenant_id_recipient_hash_role",
                schema: "komunidad",
                table: "invitations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invitation_purpose",
                schema: "komunidad",
                table: "invitations");

            migrationBuilder.AddColumn<Guid>(
                name: "unit_id",
                schema: "komunidad",
                table: "invitations",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_invitations_pending_buyer_unit",
                schema: "komunidad",
                table: "invitations",
                columns: new[] { "tenant_id", "unit_id" },
                unique: true,
                filter: "unit_id IS NOT NULL AND accepted_at IS NULL AND revoked_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_invitations_tenant_id_recipient_hash_role",
                schema: "komunidad",
                table: "invitations",
                columns: new[] { "tenant_id", "recipient_hash", "role" },
                unique: true,
                filter: "unit_id IS NULL AND accepted_at IS NULL AND revoked_at IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invitation_buyer_unit",
                schema: "komunidad",
                table: "invitations",
                sql: "(purpose = 'developer_buyer') = (unit_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invitation_purpose",
                schema: "komunidad",
                table: "invitations",
                sql: "(issued_by IS NOT NULL AND purpose IN ('onboarding', 'officer_turnover', 'role_change') AND role NOT IN ('DeveloperProjectManager', 'DeveloperTurnoverOfficer', 'DeveloperAccounting', 'DeveloperCustomerCare')) OR (issued_by IS NOT NULL AND purpose = 'developer_team' AND role IN ('DeveloperProjectManager', 'DeveloperTurnoverOfficer', 'DeveloperAccounting', 'DeveloperCustomerCare')) OR (issued_by IS NULL AND purpose = 'association_bootstrap' AND role = 'AssociationAdmin') OR (issued_by IS NOT NULL AND purpose = 'developer_buyer' AND role = 'Owner' AND ends_at IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_invitations_developer_inventory_units_tenant_id_unit_id",
                schema: "komunidad",
                table: "invitations",
                columns: new[] { "tenant_id", "unit_id" },
                principalSchema: "komunidad",
                principalTable: "developer_inventory_units",
                principalColumns: new[] { "tenant_id", "unit_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION komunidad.capture_invitation_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    v_before jsonb;
                    v_after jsonb;
                BEGIN
                    IF TG_OP <> 'INSERT' THEN
                        v_before := jsonb_build_object('role', OLD.role, 'purpose', OLD.purpose,
                            'expiresAtMicros', (extract(epoch FROM OLD.expires_at) * 1000000)::bigint,
                            'startsAtMicros', (extract(epoch FROM OLD.starts_at) * 1000000)::bigint,
                            'endsAtMicros', (extract(epoch FROM OLD.ends_at) * 1000000)::bigint,
                            'acceptedBy', OLD.accepted_by, 'acceptedAtMicros', (extract(epoch FROM OLD.accepted_at) * 1000000)::bigint,
                            'revokedAtMicros', (extract(epoch FROM OLD.revoked_at) * 1000000)::bigint,
                            'noticeVersion', OLD.notice_version, 'noticeHash', OLD.notice_hash);
                    END IF;
                    v_after := jsonb_build_object('role', NEW.role, 'purpose', NEW.purpose,
                        'expiresAtMicros', (extract(epoch FROM NEW.expires_at) * 1000000)::bigint,
                        'startsAtMicros', (extract(epoch FROM NEW.starts_at) * 1000000)::bigint,
                        'endsAtMicros', (extract(epoch FROM NEW.ends_at) * 1000000)::bigint,
                        'acceptedBy', NEW.accepted_by, 'acceptedAtMicros', (extract(epoch FROM NEW.accepted_at) * 1000000)::bigint,
                        'revokedAtMicros', (extract(epoch FROM NEW.revoked_at) * 1000000)::bigint,
                        'noticeVersion', NEW.notice_version, 'noticeHash', NEW.notice_hash);
                    IF NEW.unit_id IS NOT NULL THEN
                        v_after := v_after || jsonb_build_object('unitId', NEW.unit_id);
                        IF TG_OP <> 'INSERT' THEN
                            v_before := v_before || jsonb_build_object('unitId', OLD.unit_id);
                        END IF;
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'invitation.' || lower(TG_OP), 'invitation', NEW.id::text, v_before, v_after);
                    RETURN NULL;
                END;
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain buyer invitations and their unit assignments with a forward migration.");
    }
}
