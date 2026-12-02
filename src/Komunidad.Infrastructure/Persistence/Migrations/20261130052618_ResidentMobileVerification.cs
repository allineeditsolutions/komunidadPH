using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ResidentMobileVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "resident_mobile_contacts",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    verified_number = table.Column<string>(type: "text", nullable: true),
                    pending_number = table.Column<string>(type: "text", nullable: true),
                    protected_code_hash = table.Column<string>(type: "text", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    failed_attempts = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resident_mobile_contacts", x => new { x.tenant_id, x.user_id });
                    table.CheckConstraint("ck_resident_mobile_challenge", "(pending_number IS NULL AND protected_code_hash IS NULL AND expires_at IS NULL AND failed_attempts = 0)\nOR (pending_number IS NOT NULL AND protected_code_hash IS NOT NULL AND expires_at IS NOT NULL AND expires_at > last_requested_at\n    AND failed_attempts BETWEEN 0 AND 4)");
                    table.ForeignKey(
                        name: "FK_resident_mobile_contacts_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });
            migrationBuilder.Sql("""
                ALTER TABLE komunidad.resident_mobile_contacts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.resident_mobile_contacts FORCE ROW LEVEL SECURITY;
                CREATE POLICY own_resident_mobile ON komunidad.resident_mobile_contacts
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                        AND EXISTS (SELECT 1 FROM komunidad.memberships AS member
                            WHERE member.tenant_id = resident_mobile_contacts.tenant_id AND member.user_id = resident_mobile_contacts.user_id
                                AND member.role IN ('Owner', 'Resident') AND NOT member.is_revoked
                                AND member.starts_at <= statement_timestamp()
                                AND (member.ends_at IS NULL OR member.ends_at > statement_timestamp())));
                GRANT SELECT, INSERT ON komunidad.resident_mobile_contacts TO komunidad_app;
                GRANT UPDATE (verified_number, pending_number, protected_code_hash, expires_at, last_requested_at, failed_attempts)
                    ON komunidad.resident_mobile_contacts TO komunidad_app;

                CREATE FUNCTION komunidad.capture_resident_mobile() RETURNS trigger
                    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    prior jsonb;
                BEGIN
                    IF NEW.user_id IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid THEN
                        RAISE EXCEPTION 'Mobile contact changes require the account holder' USING ERRCODE = '42501';
                    END IF;
                    IF TG_OP = 'UPDATE' THEN
                        IF NEW.verified_number IS NOT DISTINCT FROM OLD.verified_number AND
                            NEW.pending_number IS NOT DISTINCT FROM OLD.pending_number THEN
                            RETURN NULL;
                        END IF;
                        prior := jsonb_build_object('verified', OLD.verified_number IS NOT NULL, 'pending', OLD.pending_number IS NOT NULL);
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'resident_mobile.changed', 'resident_mobile_contact',
                        NEW.user_id::text, prior,
                        jsonb_build_object('verified', NEW.verified_number IS NOT NULL, 'pending', NEW.pending_number IS NOT NULL));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_resident_mobile() FROM PUBLIC;
                CREATE TRIGGER audit_resident_mobile AFTER INSERT OR UPDATE ON komunidad.resident_mobile_contacts
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_resident_mobile();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "resident_mobile_contacts",
                schema: "komunidad");
            migrationBuilder.Sql("DROP FUNCTION komunidad.capture_resident_mobile()");
        }
    }
}
