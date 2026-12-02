using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PostedPenaltyDisputes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_charge_disputes_dues_charge_entries_tenant_id_unit_id_charg~",
                schema: "komunidad",
                table: "charge_disputes");

            migrationBuilder.DropIndex(
                name: "IX_charge_disputes_tenant_id_unit_id_charge_id",
                schema: "komunidad",
                table: "charge_disputes");

            migrationBuilder.AddColumn<Guid>(
                name: "dues_charge_id",
                schema: "komunidad",
                table: "charge_disputes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "penalty_entry_id",
                schema: "komunidad",
                table: "charge_disputes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_penalty_entries_tenant_id_unit_id_id",
                schema: "komunidad",
                table: "penalty_entries",
                columns: new[] { "tenant_id", "unit_id", "id" });

            migrationBuilder.CreateTable(
                name: "penalty_credits",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    penalty_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount_centavos = table.Column<long>(type: "bigint", nullable: false),
                    effective_on = table.Column<DateOnly>(type: "date", nullable: false),
                    posted_by = table.Column<Guid>(type: "uuid", nullable: false),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    is_waiver = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_penalty_credits", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_penalty_credit", "amount_centavos BETWEEN -9000000000000 AND -1 AND length(btrim(reason)) > 0 AND isfinite(effective_on)");
                    table.ForeignKey(
                        name: "FK_penalty_credits_penalty_entries_tenant_id_unit_id_penalty_e~",
                        columns: x => new { x.tenant_id, x.unit_id, x.penalty_entry_id },
                        principalSchema: "komunidad",
                        principalTable: "penalty_entries",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_charge_disputes_tenant_id_unit_id_dues_charge_id",
                schema: "komunidad",
                table: "charge_disputes",
                columns: new[] { "tenant_id", "unit_id", "dues_charge_id" });

            migrationBuilder.CreateIndex(
                name: "IX_charge_disputes_tenant_id_unit_id_penalty_entry_id",
                schema: "komunidad",
                table: "charge_disputes",
                columns: new[] { "tenant_id", "unit_id", "penalty_entry_id" });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.charge_disputes DISABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.charge_disputes DISABLE TRIGGER charge_dispute_audit;
                UPDATE komunidad.charge_disputes SET dues_charge_id = charge_id;
                ALTER TABLE komunidad.charge_disputes ENABLE TRIGGER charge_dispute_audit;
                ALTER TABLE komunidad.charge_disputes ENABLE ROW LEVEL SECURITY;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_charge_dispute_target",
                schema: "komunidad",
                table: "charge_disputes",
                sql: "(dues_charge_id IS NOT NULL AND dues_charge_id = charge_id AND penalty_entry_id IS NULL)\nOR (penalty_entry_id IS NOT NULL AND penalty_entry_id = charge_id AND dues_charge_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_penalty_credits_tenant_id_penalty_entry_id",
                schema: "komunidad",
                table: "penalty_credits",
                columns: new[] { "tenant_id", "penalty_entry_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_penalty_credits_tenant_id_unit_id_penalty_entry_id",
                schema: "komunidad",
                table: "penalty_credits",
                columns: new[] { "tenant_id", "unit_id", "penalty_entry_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_charge_disputes_dues_charge_entries_tenant_id_unit_id_dues_~",
                schema: "komunidad",
                table: "charge_disputes",
                columns: new[] { "tenant_id", "unit_id", "dues_charge_id" },
                principalSchema: "komunidad",
                principalTable: "dues_charge_entries",
                principalColumns: new[] { "tenant_id", "unit_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_charge_disputes_penalty_entries_tenant_id_unit_id_penalty_e~",
                schema: "komunidad",
                table: "charge_disputes",
                columns: new[] { "tenant_id", "unit_id", "penalty_entry_id" },
                principalSchema: "komunidad",
                principalTable: "penalty_entries",
                principalColumns: new[] { "tenant_id", "unit_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.penalty_credits ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.penalty_credits FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.penalty_credits
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.penalty_credits TO komunidad_app;
                ALTER TABLE komunidad.penalty_credits ADD CONSTRAINT fk_penalty_credit_poster
                    FOREIGN KEY (posted_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_penalty_credit BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.penalty_credits
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE OR REPLACE FUNCTION komunidad.capture_charge_dispute_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        IF NEW.filed_by IS DISTINCT FROM actor_id OR NEW.waived IS NOT NULL OR (
                            NEW.penalty_entry_id IS NULL AND (
                                NOT EXISTS (SELECT 1 FROM komunidad.dues_charge_entries c JOIN komunidad.billing_runs r
                                    ON r.tenant_id = c.tenant_id AND r.id = c.billing_run_id
                                    WHERE c.tenant_id = NEW.tenant_id AND c.id = NEW.dues_charge_id
                                        AND c.amount_centavos > 0 AND r.posted_at <= NEW.filed_at)
                                OR EXISTS (SELECT 1 FROM komunidad.dues_reversals c
                                    WHERE c.tenant_id = NEW.tenant_id AND c.charge_id = NEW.dues_charge_id)
                            )
                        ) OR (
                            NEW.penalty_entry_id IS NOT NULL AND (
                                NOT EXISTS (SELECT 1 FROM komunidad.penalty_entries c JOIN komunidad.penalty_runs r
                                    ON r.tenant_id = c.tenant_id AND r.id = c.run_id
                                    WHERE c.tenant_id = NEW.tenant_id AND c.id = NEW.penalty_entry_id AND r.posted_at <= NEW.filed_at)
                                OR EXISTS (SELECT 1 FROM komunidad.penalty_credits c
                                    WHERE c.tenant_id = NEW.tenant_id AND c.penalty_entry_id = NEW.penalty_entry_id)
                            )
                        ) THEN RAISE EXCEPTION 'Dispute requires an eligible posted charge' USING ERRCODE = '23514'; END IF;
                    ELSE
                        IF NEW.decided_by IS DISTINCT FROM actor_id OR NOT EXISTS (
                            SELECT 1 FROM komunidad.memberships
                            WHERE tenant_id = NEW.tenant_id AND user_id = NEW.decided_by AND role IN ('Treasurer', 'BoardMember')
                                AND NOT is_revoked AND starts_at <= NEW.decided_at AND (ends_at IS NULL OR ends_at > NEW.decided_at)
                        ) THEN RAISE EXCEPTION 'Dispute decision requires an active reviewer' USING ERRCODE = '42501'; END IF;
                        IF OLD.waived IS NOT NULL OR NEW.waived IS NULL OR (NEW.waived AND NOT EXISTS (
                            SELECT 1 FROM komunidad.dues_reversals r WHERE r.tenant_id = NEW.tenant_id AND r.charge_id = NEW.dues_charge_id
                                AND r.posted_by = NEW.decided_by AND r.posted_at = NEW.decided_at
                            UNION ALL
                            SELECT 1 FROM komunidad.penalty_credits c WHERE c.tenant_id = NEW.tenant_id AND c.penalty_entry_id = NEW.penalty_entry_id
                                AND c.is_waiver AND c.posted_by = NEW.decided_by AND c.posted_at = NEW.decided_at
                        )) THEN RAISE EXCEPTION 'Dispute decisions are final and waivers require a ledger offset' USING ERRCODE = '23514'; END IF;
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id,
                        CASE WHEN TG_OP = 'INSERT' THEN 'charge_dispute.filed' ELSE 'charge_dispute.decided' END,
                        CASE WHEN NEW.penalty_entry_id IS NULL THEN 'dues_charge' ELSE 'penalty_entry' END,
                        NEW.charge_id::text, NULL, jsonb_build_object('unitId', NEW.unit_id, 'waived', NEW.waived));
                    RETURN NULL;
                END; $$;

                CREATE FUNCTION komunidad.record_penalty_credit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NEW.posted_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid OR NOT EXISTS (
                        SELECT 1 FROM komunidad.memberships
                        WHERE tenant_id = NEW.tenant_id AND user_id = NEW.posted_by
                            AND (role = 'Treasurer' OR (NEW.is_waiver AND role = 'BoardMember'))
                            AND NOT is_revoked AND starts_at <= NEW.posted_at AND (ends_at IS NULL OR ends_at > NEW.posted_at)
                    ) THEN RAISE EXCEPTION 'Penalty credits require an active reviewer' USING ERRCODE = '42501'; END IF;
                    IF NOT EXISTS (
                        SELECT 1 FROM komunidad.penalty_entries c JOIN komunidad.penalty_runs r
                            ON r.tenant_id = c.tenant_id AND r.id = c.run_id
                        WHERE c.tenant_id = NEW.tenant_id AND c.id = NEW.penalty_entry_id AND c.unit_id = NEW.unit_id
                            AND r.posted_at <= NEW.posted_at AND NEW.amount_centavos = -c.amount_centavos
                            AND NEW.effective_on = (NEW.posted_at AT TIME ZONE 'Asia/Manila')::date
                    ) THEN RAISE EXCEPTION 'Penalty credit must offset the original penalty' USING ERRCODE = '23514'; END IF;
                    IF NEW.is_waiver AND NOT EXISTS (
                        SELECT 1 FROM komunidad.charge_disputes
                        WHERE tenant_id = NEW.tenant_id AND penalty_entry_id = NEW.penalty_entry_id AND waived
                            AND decided_by = NEW.posted_by AND decided_at = NEW.posted_at AND decision_reason = NEW.reason
                    ) OR EXISTS (
                        SELECT 1 FROM komunidad.charge_disputes
                        WHERE tenant_id = NEW.tenant_id AND penalty_entry_id = NEW.penalty_entry_id AND waived IS NULL
                    ) THEN RAISE EXCEPTION 'Penalty credit requires the dispute to be resolved' USING ERRCODE = '23514'; END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'penalty_entry.credited', 'penalty_entry', NEW.penalty_entry_id::text,
                        NULL, jsonb_build_object('creditId', NEW.id, 'unitId', NEW.unit_id, 'amountCentavos', NEW.amount_centavos,
                            'effectiveOn', NEW.effective_on, 'waiver', NEW.is_waiver));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.record_penalty_credit() FROM PUBLIC;
                CREATE CONSTRAINT TRIGGER record_penalty_credit AFTER INSERT ON komunidad.penalty_credits
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION komunidad.record_penalty_credit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain penalty disputes and credits with a forward migration.");
    }
}
