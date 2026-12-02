using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChargeDisputes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "charge_disputes",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    charge_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    filed_by = table.Column<Guid>(type: "uuid", nullable: false),
                    filed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    waived = table.Column<bool>(type: "boolean", nullable: true),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_reason = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_charge_disputes", x => new { x.tenant_id, x.charge_id });
                    table.CheckConstraint("ck_charge_dispute_decision", "(waived IS NULL AND decided_by IS NULL AND decided_at IS NULL AND decision_reason IS NULL)\nOR (waived IS NOT NULL AND decided_by IS NOT NULL AND decided_by <> filed_by AND decided_at IS NOT NULL\n    AND decided_at >= filed_at AND decision_reason IS NOT NULL AND length(btrim(decision_reason)) > 0)");
                    table.CheckConstraint("ck_charge_dispute_reason", "length(btrim(reason)) > 0");
                    table.ForeignKey(
                        name: "FK_charge_disputes_dues_charge_entries_tenant_id_unit_id_charg~",
                        columns: x => new { x.tenant_id, x.unit_id, x.charge_id },
                        principalSchema: "komunidad",
                        principalTable: "dues_charge_entries",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_charge_disputes_tenant_id_sequence",
                schema: "komunidad",
                table: "charge_disputes",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_charge_disputes_tenant_id_unit_id_charge_id",
                schema: "komunidad",
                table: "charge_disputes",
                columns: new[] { "tenant_id", "unit_id", "charge_id" });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.charge_disputes ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.charge_disputes FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.charge_disputes
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.charge_disputes TO komunidad_app;
                GRANT UPDATE (waived, decided_by, decided_at, decision_reason) ON komunidad.charge_disputes TO komunidad_app;
                ALTER TABLE komunidad.charge_disputes ADD CONSTRAINT fk_charge_dispute_filer
                    FOREIGN KEY (filed_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.charge_disputes ADD CONSTRAINT fk_charge_dispute_reviewer
                    FOREIGN KEY (decided_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_charge_dispute BEFORE DELETE OR TRUNCATE ON komunidad.charge_disputes
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_charge_dispute_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        IF NEW.filed_by IS DISTINCT FROM actor_id OR NEW.waived IS NOT NULL
                            OR NOT EXISTS (
                                SELECT 1 FROM komunidad.dues_charge_entries AS charge
                                JOIN komunidad.billing_runs AS run ON charge.tenant_id = run.tenant_id AND charge.billing_run_id = run.id
                                WHERE charge.tenant_id = NEW.tenant_id AND charge.unit_id = NEW.unit_id AND charge.id = NEW.charge_id
                                    AND charge.amount_centavos > 0 AND NEW.filed_at >= run.posted_at
                            ) OR EXISTS (
                                SELECT 1 FROM komunidad.dues_reversals WHERE tenant_id = NEW.tenant_id AND charge_id = NEW.charge_id
                            ) THEN
                            RAISE EXCEPTION 'Dispute requires an eligible posted charge' USING ERRCODE = '23514';
                        END IF;
                    ELSE
                        IF NEW.decided_by IS DISTINCT FROM actor_id OR NOT EXISTS (
                            SELECT 1 FROM komunidad.memberships
                            WHERE tenant_id = NEW.tenant_id AND user_id = NEW.decided_by AND role IN ('Treasurer', 'BoardMember')
                                AND NOT is_revoked AND starts_at <= NEW.decided_at AND (ends_at IS NULL OR ends_at > NEW.decided_at)
                        ) THEN
                            RAISE EXCEPTION 'Dispute decision requires an active reviewer' USING ERRCODE = '42501';
                        END IF;
                        IF OLD.waived IS NOT NULL OR NEW.waived IS NULL OR (NEW.waived AND NOT EXISTS (
                            SELECT 1 FROM komunidad.dues_reversals
                            WHERE tenant_id = NEW.tenant_id AND charge_id = NEW.charge_id
                                AND posted_by = NEW.decided_by AND posted_at = NEW.decided_at
                        )) THEN
                            RAISE EXCEPTION 'Dispute decisions are final and waivers require a ledger offset' USING ERRCODE = '23514';
                        END IF;
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id,
                        CASE WHEN TG_OP = 'INSERT' THEN 'charge_dispute.filed' ELSE 'charge_dispute.decided' END,
                        'dues_charge', NEW.charge_id::text, NULL, jsonb_build_object('unitId', NEW.unit_id, 'waived', NEW.waived));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_charge_dispute_audit() FROM PUBLIC;
                CREATE TRIGGER charge_dispute_audit AFTER INSERT OR UPDATE ON komunidad.charge_disputes
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_charge_dispute_audit();

                CREATE FUNCTION komunidad.require_charge_dispute_review() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF EXISTS (
                        SELECT 1 FROM komunidad.charge_disputes
                        WHERE tenant_id = NEW.tenant_id AND charge_id = NEW.charge_id AND waived IS NULL
                    ) THEN
                        RAISE EXCEPTION 'Open disputes require a decision before a charge can be reversed' USING ERRCODE = '23514';
                    END IF;
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.require_charge_dispute_review() FROM PUBLIC;
                CREATE CONSTRAINT TRIGGER require_charge_dispute_review AFTER INSERT ON komunidad.dues_reversals
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION komunidad.require_charge_dispute_review();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain the dispute and decision history with a forward migration.");
    }
}
