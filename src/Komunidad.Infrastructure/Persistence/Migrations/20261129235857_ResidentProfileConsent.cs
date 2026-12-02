using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ResidentProfileConsent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "resident_consents",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    community_updates = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resident_consents", x => new { x.tenant_id, x.user_id });
                    table.ForeignKey(
                        name: "FK_resident_consents_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.resident_consents ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.resident_consents FORCE ROW LEVEL SECURITY;
                CREATE POLICY own_resident_consent ON komunidad.resident_consents
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                        AND EXISTS (SELECT 1 FROM komunidad.memberships AS member
                            WHERE member.tenant_id = resident_consents.tenant_id AND member.user_id = resident_consents.user_id
                                AND member.role IN ('Owner', 'Resident') AND NOT member.is_revoked
                                AND member.starts_at <= statement_timestamp()
                                AND (member.ends_at IS NULL OR member.ends_at > statement_timestamp())));
                GRANT SELECT, INSERT ON komunidad.resident_consents TO komunidad_app;
                GRANT UPDATE (community_updates) ON komunidad.resident_consents TO komunidad_app;

                CREATE FUNCTION komunidad.capture_resident_consent() RETURNS trigger
                    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    previous_choice boolean := false;
                BEGIN
                    IF NEW.user_id IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid THEN
                        RAISE EXCEPTION 'Consent changes require the account holder' USING ERRCODE = '42501';
                    END IF;
                    IF TG_OP = 'UPDATE' THEN previous_choice := OLD.community_updates; END IF;
                    IF previous_choice IS DISTINCT FROM NEW.community_updates THEN
                        PERFORM komunidad.append_audit(NEW.tenant_id, 'resident_consent.changed', 'resident_consent', NEW.user_id::text,
                            jsonb_build_object('communityUpdates', previous_choice),
                            jsonb_build_object('communityUpdates', NEW.community_updates));
                    END IF;
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_resident_consent() FROM PUBLIC;
                CREATE TRIGGER audit_resident_consent AFTER INSERT OR UPDATE ON komunidad.resident_consents
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_resident_consent();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "resident_consents",
                schema: "komunidad");
            migrationBuilder.Sql("DROP FUNCTION komunidad.capture_resident_consent()");
        }
    }
}
