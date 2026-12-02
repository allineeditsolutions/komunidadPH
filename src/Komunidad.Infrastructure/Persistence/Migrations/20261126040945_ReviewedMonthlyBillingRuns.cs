using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReviewedMonthlyBillingRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_billable_spaces_tenant_id_unit_id_id",
                schema: "komunidad",
                table: "billable_spaces",
                columns: new[] { "tenant_id", "unit_id", "id" });

            migrationBuilder.CreateTable(
                name: "billing_runs",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    period = table.Column<DateOnly>(type: "date", nullable: false),
                    due_on = table.Column<DateOnly>(type: "date", nullable: false),
                    settings_snapshot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    review_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    posted_by = table.Column<Guid>(type: "uuid", nullable: false),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    unit_count = table.Column<int>(type: "integer", nullable: false),
                    entry_count = table.Column<int>(type: "integer", nullable: false),
                    total_centavos = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_billing_runs", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_billing_run_period", "isfinite(due_on) AND period = date_trunc('month', due_on::timestamp)::date");
                    table.CheckConstraint("ck_billing_run_review_hash", "review_hash ~ '^[0-9a-f]{64}$'");
                    table.CheckConstraint("ck_billing_run_totals", "unit_count > 0 AND entry_count >= unit_count AND total_centavos BETWEEN 0 AND 9000000000000000");
                    table.ForeignKey(
                        name: "FK_billing_runs_setting_snapshots_tenant_id_settings_snapshot_~",
                        columns: x => new { x.tenant_id, x.settings_snapshot_id },
                        principalSchema: "komunidad",
                        principalTable: "setting_snapshots",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dues_charge_entries",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    billing_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    space_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(14,4)", precision: 14, scale: 4, nullable: false),
                    amount_centavos = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dues_charge_entries", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_dues_charge_amount", "amount_centavos BETWEEN 0 AND 9000000000000");
                    table.CheckConstraint("ck_dues_charge_quantity", "quantity > 0 AND quantity < 10000000000");
                    table.ForeignKey(
                        name: "FK_dues_charge_entries_billable_spaces_tenant_id_unit_id_space~",
                        columns: x => new { x.tenant_id, x.unit_id, x.space_id },
                        principalSchema: "komunidad",
                        principalTable: "billable_spaces",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_dues_charge_entries_billing_rates_tenant_id_rate_id",
                        columns: x => new { x.tenant_id, x.rate_id },
                        principalSchema: "komunidad",
                        principalTable: "billing_rates",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_dues_charge_entries_billing_runs_tenant_id_billing_run_id",
                        columns: x => new { x.tenant_id, x.billing_run_id },
                        principalSchema: "komunidad",
                        principalTable: "billing_runs",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_dues_charge_entries_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalSchema: "komunidad",
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_billing_runs_tenant_id_period",
                schema: "komunidad",
                table: "billing_runs",
                columns: new[] { "tenant_id", "period" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_billing_runs_tenant_id_settings_snapshot_id",
                schema: "komunidad",
                table: "billing_runs",
                columns: new[] { "tenant_id", "settings_snapshot_id" });

            migrationBuilder.CreateIndex(
                name: "IX_dues_charge_entries_tenant_id_billing_run_id_unit_id",
                schema: "komunidad",
                table: "dues_charge_entries",
                columns: new[] { "tenant_id", "billing_run_id", "unit_id" },
                unique: true,
                filter: "space_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_dues_charge_entries_tenant_id_billing_run_id_unit_id_space_~",
                schema: "komunidad",
                table: "dues_charge_entries",
                columns: new[] { "tenant_id", "billing_run_id", "unit_id", "space_id" },
                unique: true,
                filter: "space_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_dues_charge_entries_tenant_id_rate_id",
                schema: "komunidad",
                table: "dues_charge_entries",
                columns: new[] { "tenant_id", "rate_id" });

            migrationBuilder.CreateIndex(
                name: "IX_dues_charge_entries_tenant_id_unit_id_space_id",
                schema: "komunidad",
                table: "dues_charge_entries",
                columns: new[] { "tenant_id", "unit_id", "space_id" });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.billing_runs ADD COLUMN posting_xid xid8 NOT NULL DEFAULT pg_current_xact_id();
                DO $$
                DECLARE table_name text;
                BEGIN
                    FOREACH table_name IN ARRAY ARRAY['billing_runs', 'dues_charge_entries'] LOOP
                        EXECUTE format('ALTER TABLE komunidad.%I ENABLE ROW LEVEL SECURITY', table_name);
                        EXECUTE format('ALTER TABLE komunidad.%I FORCE ROW LEVEL SECURITY', table_name);
                        EXECUTE format('CREATE POLICY tenant_isolation ON komunidad.%I
                            USING (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)
                            WITH CHECK (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)', table_name);
                        EXECUTE format('GRANT SELECT, INSERT ON komunidad.%I TO komunidad_app', table_name);
                        EXECUTE format('CREATE TRIGGER preserve_posted_dues BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.%I
                            FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable()', table_name);
                    END LOOP;
                END; $$;
                REVOKE INSERT ON komunidad.billing_runs FROM komunidad_app;
                GRANT INSERT (tenant_id, id, period, due_on, settings_snapshot_id, review_hash,
                    posted_by, posted_at, unit_count, entry_count, total_centavos) ON komunidad.billing_runs TO komunidad_app;
                ALTER TABLE komunidad.billing_runs ADD CONSTRAINT fk_billing_run_poster
                    FOREIGN KEY (posted_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;

                CREATE FUNCTION komunidad.capture_billing_run_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NEW.posted_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid THEN
                        RAISE EXCEPTION 'Billing run requires the identified treasurer' USING ERRCODE = '42501';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'billing_run.posted', 'billing_run', NEW.id::text, NULL,
                        jsonb_build_object('period', NEW.period, 'dueOn', NEW.due_on, 'snapshotId', NEW.settings_snapshot_id,
                            'reviewSha256', NEW.review_hash, 'units', NEW.unit_count, 'entries', NEW.entry_count, 'totalCentavos', NEW.total_centavos));
                    RETURN NULL;
                END; $$;
                CREATE FUNCTION komunidad.validate_dues_charge_insert() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM komunidad.billing_runs AS run
                        JOIN komunidad.billing_rates AS rate ON rate.tenant_id = run.tenant_id AND rate.id = NEW.rate_id
                        WHERE run.tenant_id = NEW.tenant_id AND run.id = NEW.billing_run_id
                            AND run.posting_xid = pg_current_xact_id() AND rate.approved
                            AND rate.effective_from <= run.due_on
                            AND NEW.amount_centavos = round(NEW.quantity * rate.amount_centavos)
                    ) THEN
                        RAISE EXCEPTION 'Charges require a new run and a matching approved rate' USING ERRCODE = '23514';
                    END IF;
                    RETURN NULL;
                END; $$;
                CREATE FUNCTION komunidad.validate_billing_run_totals() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    entries bigint;
                    units bigint;
                    base_entries bigint;
                    total numeric;
                BEGIN
                    SELECT count(*), count(DISTINCT unit_id), count(*) FILTER (WHERE space_id IS NULL), coalesce(sum(amount_centavos), 0)
                    INTO entries, units, base_entries, total FROM komunidad.dues_charge_entries
                    WHERE tenant_id = NEW.tenant_id AND billing_run_id = NEW.id;
                    IF entries <> NEW.entry_count OR units <> NEW.unit_count OR base_entries <> NEW.unit_count OR total <> NEW.total_centavos THEN
                        RAISE EXCEPTION 'Billing run charges do not match the posted totals' USING ERRCODE = '23514';
                    END IF;
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_billing_run_audit() FROM PUBLIC;
                REVOKE ALL ON FUNCTION komunidad.validate_dues_charge_insert() FROM PUBLIC;
                REVOKE ALL ON FUNCTION komunidad.validate_billing_run_totals() FROM PUBLIC;
                CREATE TRIGGER billing_run_audit AFTER INSERT ON komunidad.billing_runs
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_billing_run_audit();
                CREATE TRIGGER validate_dues_charge AFTER INSERT ON komunidad.dues_charge_entries
                    FOR EACH ROW EXECUTE FUNCTION komunidad.validate_dues_charge_insert();
                CREATE CONSTRAINT TRIGGER billing_run_totals AFTER INSERT ON komunidad.billing_runs
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION komunidad.validate_billing_run_totals();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Retain posted billing runs and charges with a forward migration.");
        }
    }
}
