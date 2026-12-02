using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BillToTenantAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "resident_grant_id",
                schema: "komunidad",
                table: "unit_occupancies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_unit_grants_tenant_id_unit_id_id",
                schema: "komunidad",
                table: "unit_grants",
                columns: new[] { "tenant_id", "unit_id", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_unit_occupancies_tenant_id_unit_id_resident_grant_id",
                schema: "komunidad",
                table: "unit_occupancies",
                columns: new[] { "tenant_id", "unit_id", "resident_grant_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_unit_occupancies_unit_grants_tenant_id_unit_id_resident_gra~",
                schema: "komunidad",
                table: "unit_occupancies",
                columns: new[] { "tenant_id", "unit_id", "resident_grant_id" },
                principalSchema: "komunidad",
                principalTable: "unit_grants",
                principalColumns: new[] { "tenant_id", "unit_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                GRANT UPDATE (resident_grant_id) ON komunidad.unit_occupancies TO komunidad_app;
                DROP TRIGGER occupancy_audit ON komunidad.unit_occupancies;
                CREATE TRIGGER occupancy_audit AFTER INSERT OR UPDATE OF ends_on ON komunidad.unit_occupancies
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_property_audit();

                CREATE FUNCTION komunidad.capture_resident_billing_link() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF TG_OP = 'INSERT' AND NEW.resident_grant_id IS NULL THEN RETURN NULL; END IF;
                    IF TG_OP = 'UPDATE' AND NEW.resident_grant_id IS NOT DISTINCT FROM OLD.resident_grant_id THEN RETURN NULL; END IF;
                    IF NEW.relation <> 'Tenant' OR (NEW.resident_grant_id IS NOT NULL AND NOT EXISTS (
                        SELECT 1 FROM komunidad.unit_grants AS grant_record
                        WHERE grant_record.tenant_id = NEW.tenant_id AND grant_record.unit_id = NEW.unit_id
                            AND grant_record.id = NEW.resident_grant_id AND grant_record.role = 'Resident'
                    )) THEN
                        RAISE EXCEPTION 'Billing access requires a Resident grant and tenant occupancy' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'occupancy.resident_access_changed', 'unit_occupancy', NEW.id::text,
                        CASE WHEN TG_OP = 'UPDATE' THEN jsonb_build_object('residentGrantId', OLD.resident_grant_id) END,
                        jsonb_build_object('unitId', NEW.unit_id, 'residentGrantId', NEW.resident_grant_id));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_resident_billing_link() FROM PUBLIC;
                CREATE TRIGGER resident_billing_link_audit AFTER INSERT OR UPDATE OF resident_grant_id ON komunidad.unit_occupancies
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_resident_billing_link();

                CREATE OR REPLACE FUNCTION komunidad.capture_bank_deposit_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    local_date date := (NEW.submitted_at AT TIME ZONE 'Asia/Manila')::date;
                BEGIN
                    IF NEW.submitted_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid
                        OR NOT EXISTS (
                            SELECT 1 FROM komunidad.memberships AS member
                            JOIN komunidad.unit_grants AS grant_record ON grant_record.tenant_id = member.tenant_id
                                AND grant_record.user_id = member.user_id AND grant_record.role = member.role
                            WHERE member.tenant_id = NEW.tenant_id AND member.user_id = NEW.submitted_by
                                AND NOT member.is_revoked AND member.starts_at <= NEW.submitted_at
                                AND (member.ends_at IS NULL OR member.ends_at > NEW.submitted_at)
                                AND grant_record.unit_id = NEW.unit_id AND grant_record.revoked_at IS NULL
                                AND grant_record.starts_at <= NEW.submitted_at AND (grant_record.ends_at IS NULL OR grant_record.ends_at > NEW.submitted_at)
                                AND (member.role = 'Owner' OR (member.role = 'Resident' AND EXISTS (
                                    SELECT 1 FROM komunidad.units AS unit
                                    JOIN komunidad.unit_occupancies AS occupancy ON occupancy.tenant_id = unit.tenant_id
                                        AND occupancy.unit_id = unit.id AND occupancy.id = unit.bill_to_occupancy_id
                                    WHERE unit.tenant_id = NEW.tenant_id AND unit.id = NEW.unit_id AND occupancy.relation = 'Tenant'
                                        AND occupancy.resident_grant_id = grant_record.id
                                        AND occupancy.starts_on <= local_date AND occupancy.ends_on > local_date
                                )))
                        ) THEN
                        RAISE EXCEPTION 'Bank deposit requires authorized billing access' USING ERRCODE = '42501';
                    END IF;
                    IF NEW.proof_sha256 <> encode(sha256(NEW.proof), 'hex') THEN
                        RAISE EXCEPTION 'Bank deposit proof digest does not match' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'bank_deposit.submitted', 'bank_deposit', NEW.id::text, NULL,
                        jsonb_build_object('unitId', NEW.unit_id, 'amountCentavos', NEW.amount_centavos, 'proofSha256', NEW.proof_sha256));
                    RETURN NULL;
                END; $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain linked tenant access and submitted deposits with a forward migration.");
    }
}
