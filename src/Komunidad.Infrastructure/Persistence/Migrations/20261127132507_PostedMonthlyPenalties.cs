using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PostedMonthlyPenalties : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "penalty_runs",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    period = table.Column<DateOnly>(type: "date", nullable: false),
                    assessed_on = table.Column<DateOnly>(type: "date", nullable: false),
                    settings_snapshot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    review_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    monthly_percent = table.Column<int>(type: "integer", nullable: false),
                    entry_count = table.Column<int>(type: "integer", nullable: false),
                    total_centavos = table.Column<long>(type: "bigint", nullable: false),
                    posted_by = table.Column<Guid>(type: "uuid", nullable: false),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_penalty_runs", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_penalty_run_period", "isfinite(assessed_on) AND period = date_trunc('month', assessed_on::timestamp)::date");
                    table.CheckConstraint("ck_penalty_run_review", "review_hash ~ '^[0-9a-f]{64}$' AND monthly_percent BETWEEN 1 AND 100");
                    table.CheckConstraint("ck_penalty_run_total", "entry_count > 0 AND total_centavos BETWEEN 1 AND 9000000000000000");
                    table.ForeignKey(
                        name: "FK_penalty_runs_setting_snapshots_tenant_id_settings_snapshot_~",
                        columns: x => new { x.tenant_id, x.settings_snapshot_id },
                        principalSchema: "komunidad",
                        principalTable: "setting_snapshots",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "penalty_entries",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    charge_id = table.Column<Guid>(type: "uuid", nullable: false),
                    principal_centavos = table.Column<long>(type: "bigint", nullable: false),
                    amount_centavos = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_penalty_entries", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_penalty_entry_amount", "amount_centavos BETWEEN 1 AND principal_centavos AND principal_centavos <= 9000000000000");
                    table.ForeignKey(
                        name: "FK_penalty_entries_dues_charge_entries_tenant_id_unit_id_charg~",
                        columns: x => new { x.tenant_id, x.unit_id, x.charge_id },
                        principalSchema: "komunidad",
                        principalTable: "dues_charge_entries",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_penalty_entries_penalty_runs_tenant_id_run_id",
                        columns: x => new { x.tenant_id, x.run_id },
                        principalSchema: "komunidad",
                        principalTable: "penalty_runs",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_penalty_entries_tenant_id_run_id_charge_id",
                schema: "komunidad",
                table: "penalty_entries",
                columns: new[] { "tenant_id", "run_id", "charge_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_penalty_entries_tenant_id_unit_id_charge_id",
                schema: "komunidad",
                table: "penalty_entries",
                columns: new[] { "tenant_id", "unit_id", "charge_id" });

            migrationBuilder.CreateIndex(
                name: "IX_penalty_runs_tenant_id_period",
                schema: "komunidad",
                table: "penalty_runs",
                columns: new[] { "tenant_id", "period" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_penalty_runs_tenant_id_settings_snapshot_id",
                schema: "komunidad",
                table: "penalty_runs",
                columns: new[] { "tenant_id", "settings_snapshot_id" });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.penalty_runs ADD COLUMN posting_transaction xid8 NOT NULL DEFAULT pg_current_xact_id();
                ALTER TABLE komunidad.penalty_runs ADD CONSTRAINT fk_penalty_run_poster
                    FOREIGN KEY (posted_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.penalty_runs ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.penalty_runs FORCE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.penalty_entries ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.penalty_entries FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.penalty_runs
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                CREATE POLICY tenant_isolation ON komunidad.penalty_entries
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.penalty_runs, komunidad.penalty_entries TO komunidad_app;
                CREATE TRIGGER preserve_penalty_run BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.penalty_runs
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();
                CREATE TRIGGER preserve_penalty_entry BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.penalty_entries
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.validate_penalty_run() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NEW.posted_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid
                        OR NEW.posting_transaction <> pg_current_xact_id() OR NOT EXISTS (
                            SELECT 1 FROM komunidad.memberships AS member
                            WHERE member.tenant_id = NEW.tenant_id AND member.user_id = NEW.posted_by AND member.role = 'Treasurer'
                                AND NOT member.is_revoked AND member.starts_at <= NEW.posted_at
                                AND (member.ends_at IS NULL OR member.ends_at > NEW.posted_at)
                        ) THEN RAISE EXCEPTION 'Penalty posting requires an active treasurer' USING ERRCODE = '42501'; END IF;
                    IF NEW.assessed_on <> (NEW.posted_at AT TIME ZONE 'Asia/Manila')::date OR NOT EXISTS (
                        SELECT 1 FROM komunidad.setting_snapshots AS snapshot
                        CROSS JOIN LATERAL jsonb_array_elements(snapshot.payload) AS rule(value)
                        JOIN komunidad.setting_versions AS version ON version.tenant_id = snapshot.tenant_id
                            AND version.id = (rule.value->>'versionId')::uuid AND version.key = 'billing.monthly_penalty_percent'
                        JOIN komunidad.setting_decisions AS decision ON decision.tenant_id = version.tenant_id AND decision.version_id = version.id
                        WHERE snapshot.tenant_id = NEW.tenant_id AND snapshot.id = NEW.settings_snapshot_id
                            AND snapshot.captured_at = NEW.posted_at AND rule.value->>'key' = version.key
                            AND version.value = to_jsonb(NEW.monthly_percent) AND decision.approved
                            AND greatest(decision.decided_at, version.requested_effective_at) <= NEW.posted_at
                    ) THEN RAISE EXCEPTION 'Penalty posting requires its approved rate and assessment date' USING ERRCODE = '23514'; END IF;
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.validate_penalty_run() FROM PUBLIC;
                CREATE TRIGGER validate_penalty_run AFTER INSERT ON komunidad.penalty_runs
                    FOR EACH ROW EXECUTE FUNCTION komunidad.validate_penalty_run();

                CREATE FUNCTION komunidad.validate_penalty_entry() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM komunidad.penalty_runs AS run
                        JOIN komunidad.setting_snapshots AS snapshot ON snapshot.tenant_id = run.tenant_id AND snapshot.id = run.settings_snapshot_id
                        CROSS JOIN LATERAL jsonb_array_elements(snapshot.payload) AS rule(value)
                        JOIN komunidad.dues_charge_entries AS charge ON charge.tenant_id = run.tenant_id AND charge.id = NEW.charge_id
                        JOIN komunidad.billing_runs AS billing ON billing.tenant_id = charge.tenant_id AND billing.id = charge.billing_run_id
                        WHERE run.tenant_id = NEW.tenant_id AND run.id = NEW.run_id AND run.posting_transaction = pg_current_xact_id()
                            AND charge.unit_id = NEW.unit_id AND charge.amount_centavos >= NEW.principal_centavos
                            AND NEW.amount_centavos = round(NEW.principal_centavos::numeric * run.monthly_percent / 100)
                            AND billing.posted_at <= run.posted_at
                            AND billing.due_on < run.assessed_on -
                                CASE WHEN rule.value->>'key' = 'billing.grace_days' THEN (rule.value->>'value')::integer END
                            AND NOT EXISTS (SELECT 1 FROM komunidad.charge_disputes d WHERE d.tenant_id = run.tenant_id
                                AND d.charge_id = charge.id AND d.filed_at <= run.posted_at AND d.waived IS NULL)
                            AND NOT EXISTS (SELECT 1 FROM komunidad.dues_reversals r WHERE r.tenant_id = run.tenant_id
                                AND r.charge_id = charge.id AND r.posted_at <= run.posted_at AND r.effective_on <= run.assessed_on)
                    ) THEN RAISE EXCEPTION 'Penalty requires an eligible original charge and matching assessment' USING ERRCODE = '23514'; END IF;
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.validate_penalty_entry() FROM PUBLIC;
                CREATE TRIGGER validate_penalty_entry AFTER INSERT ON komunidad.penalty_entries
                    FOR EACH ROW EXECUTE FUNCTION komunidad.validate_penalty_entry();

                CREATE FUNCTION komunidad.record_penalty_run() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM komunidad.penalty_entries WHERE tenant_id = NEW.tenant_id AND run_id = NEW.id
                        HAVING count(*) = NEW.entry_count AND sum(amount_centavos) = NEW.total_centavos
                    ) THEN RAISE EXCEPTION 'Penalty run totals must match its entries' USING ERRCODE = '23514'; END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'penalty_run.posted', 'penalty_run', NEW.id::text, NULL,
                        jsonb_build_object('assessedOn', NEW.assessed_on, 'entryCount', NEW.entry_count, 'totalCentavos', NEW.total_centavos,
                            'monthlyPercent', NEW.monthly_percent, 'settingsSnapshotId', NEW.settings_snapshot_id, 'reviewHash', NEW.review_hash));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.record_penalty_run() FROM PUBLIC;
                CREATE CONSTRAINT TRIGGER record_penalty_run AFTER INSERT ON komunidad.penalty_runs
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION komunidad.record_penalty_run();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain monthly penalty assessments and ledger history with a forward migration.");
    }
}
