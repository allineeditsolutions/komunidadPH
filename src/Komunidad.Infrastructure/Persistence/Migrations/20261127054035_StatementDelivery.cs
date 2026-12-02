using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StatementDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "statement_deliveries",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    grant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recipient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occupancy_id = table.Column<Guid>(type: "uuid", nullable: true),
                    delivered_by = table.Column<Guid>(type: "uuid", nullable: false),
                    delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_statement_deliveries", x => new { x.tenant_id, x.run_id, x.unit_id });
                    table.ForeignKey(
                        name: "FK_statement_deliveries_billing_runs_tenant_id_run_id",
                        columns: x => new { x.tenant_id, x.run_id },
                        principalSchema: "komunidad",
                        principalTable: "billing_runs",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_statement_deliveries_unit_grants_tenant_id_unit_id_grant_id",
                        columns: x => new { x.tenant_id, x.unit_id, x.grant_id },
                        principalSchema: "komunidad",
                        principalTable: "unit_grants",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_statement_deliveries_unit_occupancies_tenant_id_unit_id_occ~",
                        columns: x => new { x.tenant_id, x.unit_id, x.occupancy_id },
                        principalSchema: "komunidad",
                        principalTable: "unit_occupancies",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_statement_deliveries_tenant_id_recipient_id_delivered_at",
                schema: "komunidad",
                table: "statement_deliveries",
                columns: new[] { "tenant_id", "recipient_id", "delivered_at" });

            migrationBuilder.CreateIndex(
                name: "IX_statement_deliveries_tenant_id_unit_id_grant_id",
                schema: "komunidad",
                table: "statement_deliveries",
                columns: new[] { "tenant_id", "unit_id", "grant_id" });

            migrationBuilder.CreateIndex(
                name: "IX_statement_deliveries_tenant_id_unit_id_occupancy_id",
                schema: "komunidad",
                table: "statement_deliveries",
                columns: new[] { "tenant_id", "unit_id", "occupancy_id" });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.statement_deliveries ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.statement_deliveries FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.statement_deliveries
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.statement_deliveries TO komunidad_app;
                ALTER TABLE komunidad.statement_deliveries ADD CONSTRAINT fk_statement_delivery_sender
                    FOREIGN KEY (delivered_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_statement_delivery BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.statement_deliveries
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_statement_delivery() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    local_date date := (NEW.delivered_at AT TIME ZONE 'Asia/Manila')::date;
                BEGIN
                    IF NEW.delivered_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid
                        OR NOT EXISTS (
                            SELECT 1 FROM komunidad.memberships AS member
                            WHERE member.tenant_id = NEW.tenant_id AND member.user_id = NEW.delivered_by
                                AND member.role = 'Treasurer' AND NOT member.is_revoked
                                AND member.starts_at <= NEW.delivered_at AND (member.ends_at IS NULL OR member.ends_at > NEW.delivered_at)
                        ) THEN
                        RAISE EXCEPTION 'Statement delivery requires a treasurer' USING ERRCODE = '42501';
                    END IF;
                    IF NOT EXISTS (
                        SELECT 1 FROM komunidad.dues_charge_entries AS charge
                        JOIN komunidad.billing_runs AS run ON run.tenant_id = charge.tenant_id AND run.id = charge.billing_run_id
                        JOIN komunidad.units AS unit ON unit.tenant_id = charge.tenant_id AND unit.id = charge.unit_id
                        JOIN komunidad.unit_grants AS grant_record ON grant_record.tenant_id = unit.tenant_id AND grant_record.unit_id = unit.id
                            AND grant_record.id = NEW.grant_id
                        JOIN komunidad.memberships AS member ON member.tenant_id = grant_record.tenant_id
                            AND member.user_id = grant_record.user_id AND member.role = grant_record.role
                        LEFT JOIN komunidad.unit_occupancies AS term ON term.tenant_id = unit.tenant_id AND term.unit_id = unit.id
                            AND term.id = unit.bill_to_occupancy_id AND term.relation = 'Tenant'
                            AND term.starts_on <= local_date AND term.ends_on > local_date
                        WHERE charge.tenant_id = NEW.tenant_id AND charge.unit_id = NEW.unit_id
                            AND charge.billing_run_id = NEW.run_id AND charge.space_id IS NULL AND run.posted_at <= NEW.delivered_at
                            AND grant_record.user_id = NEW.recipient_id AND grant_record.revoked_at IS NULL
                            AND grant_record.starts_at <= NEW.delivered_at AND (grant_record.ends_at IS NULL OR grant_record.ends_at > NEW.delivered_at)
                            AND NOT member.is_revoked AND member.starts_at <= NEW.delivered_at
                            AND (member.ends_at IS NULL OR member.ends_at > NEW.delivered_at)
                            AND ((term.id IS NULL AND NEW.occupancy_id IS NULL AND grant_record.role = 'Owner')
                                OR (term.id = NEW.occupancy_id AND term.resident_grant_id = grant_record.id AND grant_record.role = 'Resident'
                                    AND term.starts_on <= run.due_on AND term.ends_on > run.due_on))
                    ) THEN
                        RAISE EXCEPTION 'Statement delivery requires an eligible bill-to account' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'statement.delivered', 'statement_delivery', NEW.run_id::text, NULL,
                        jsonb_build_object('unitId', NEW.unit_id, 'recipientId', NEW.recipient_id, 'occupancyId', NEW.occupancy_id));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_statement_delivery() FROM PUBLIC;
                CREATE TRIGGER statement_delivery_audit AFTER INSERT ON komunidad.statement_deliveries
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_statement_delivery();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain statement delivery history with a forward migration.");
    }
}
