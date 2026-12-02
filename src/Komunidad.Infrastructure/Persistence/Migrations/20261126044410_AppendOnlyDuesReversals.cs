using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AppendOnlyDuesReversals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_dues_charge_entries_tenant_id_unit_id_id",
                schema: "komunidad",
                table: "dues_charge_entries",
                columns: new[] { "tenant_id", "unit_id", "id" });

            migrationBuilder.CreateTable(
                name: "dues_reversals",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    charge_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount_centavos = table.Column<long>(type: "bigint", nullable: false),
                    effective_on = table.Column<DateOnly>(type: "date", nullable: false),
                    reason = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    posted_by = table.Column<Guid>(type: "uuid", nullable: false),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dues_reversals", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_dues_reversal_amount", "amount_centavos BETWEEN -9000000000000 AND 0");
                    table.CheckConstraint("ck_dues_reversal_details", "length(btrim(reason)) > 0 AND isfinite(effective_on)");
                    table.ForeignKey(
                        name: "FK_dues_reversals_dues_charge_entries_tenant_id_unit_id_charge~",
                        columns: x => new { x.tenant_id, x.unit_id, x.charge_id },
                        principalSchema: "komunidad",
                        principalTable: "dues_charge_entries",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_dues_reversals_tenant_id_charge_id",
                schema: "komunidad",
                table: "dues_reversals",
                columns: new[] { "tenant_id", "charge_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_dues_reversals_tenant_id_unit_id_charge_id",
                schema: "komunidad",
                table: "dues_reversals",
                columns: new[] { "tenant_id", "unit_id", "charge_id" });

            migrationBuilder.CreateIndex(
                name: "IX_dues_reversals_tenant_id_unit_id_effective_on",
                schema: "komunidad",
                table: "dues_reversals",
                columns: new[] { "tenant_id", "unit_id", "effective_on" });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.dues_reversals ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.dues_reversals FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.dues_reversals
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.dues_reversals TO komunidad_app;
                ALTER TABLE komunidad.dues_reversals ADD CONSTRAINT fk_dues_reversal_poster
                    FOREIGN KEY (posted_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_dues_reversal BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.dues_reversals
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_dues_reversal_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NEW.posted_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid THEN
                        RAISE EXCEPTION 'Dues reversal requires the identified treasurer' USING ERRCODE = '42501';
                    END IF;
                    IF NOT EXISTS (
                        SELECT 1 FROM komunidad.dues_charge_entries AS charge
                        JOIN komunidad.billing_runs AS run ON run.tenant_id = charge.tenant_id AND run.id = charge.billing_run_id
                        WHERE charge.tenant_id = NEW.tenant_id AND charge.unit_id = NEW.unit_id AND charge.id = NEW.charge_id
                            AND NEW.amount_centavos = -charge.amount_centavos AND NEW.posted_at >= run.posted_at
                            AND NEW.effective_on = greatest(run.due_on, (NEW.posted_at AT TIME ZONE 'Asia/Manila')::date)
                    ) THEN
                        RAISE EXCEPTION 'Dues reversal must offset its original charge' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'dues_charge.reversed', 'dues_reversal', NEW.id::text, NULL,
                        jsonb_build_object('chargeId', NEW.charge_id, 'unitId', NEW.unit_id,
                            'amountCentavos', NEW.amount_centavos, 'effectiveOn', NEW.effective_on));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_dues_reversal_audit() FROM PUBLIC;
                CREATE TRIGGER dues_reversal_audit AFTER INSERT ON komunidad.dues_reversals
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_dues_reversal_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Retain posted dues reversal history with a forward migration.");
        }
    }
}
