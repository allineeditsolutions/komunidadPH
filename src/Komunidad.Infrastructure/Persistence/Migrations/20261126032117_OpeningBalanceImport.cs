using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OpeningBalanceImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "opening_balances",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    import_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_row = table.Column<int>(type: "integer", nullable: false),
                    source_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    amount_centavos = table.Column<long>(type: "bigint", nullable: false),
                    as_of = table.Column<DateOnly>(type: "date", nullable: false),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    flag_reason = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_opening_balances", x => new { x.tenant_id, x.id });
                    table.UniqueConstraint("AK_opening_balances_tenant_id_unit_id_id", x => new { x.tenant_id, x.unit_id, x.id });
                    table.CheckConstraint("ck_opening_balance_amount", "amount_centavos BETWEEN -9000000000000 AND 9000000000000");
                    table.CheckConstraint("ck_opening_balance_decision", "(decided_at IS NULL AND decided_by IS NULL AND flag_reason IS NULL) OR\n(decided_at IS NOT NULL AND decided_by IS NOT NULL AND decided_at >= submitted_at\n    AND (flag_reason IS NULL OR length(btrim(flag_reason)) > 0))");
                    table.CheckConstraint("ck_opening_balance_source", "source_row >= 2 AND source_hash ~ '^[0-9a-f]{64}$' AND isfinite(as_of)");
                    table.ForeignKey(
                        name: "FK_opening_balances_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalSchema: "komunidad",
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "unit_opening_entries",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    opening_balance_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount_centavos = table.Column<long>(type: "bigint", nullable: false),
                    as_of = table.Column<DateOnly>(type: "date", nullable: false),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_unit_opening_entries", x => new { x.tenant_id, x.unit_id });
                    table.ForeignKey(
                        name: "FK_unit_opening_entries_opening_balances_tenant_id_unit_id_ope~",
                        columns: x => new { x.tenant_id, x.unit_id, x.opening_balance_id },
                        principalSchema: "komunidad",
                        principalTable: "opening_balances",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_opening_balances_tenant_id_sequence",
                schema: "komunidad",
                table: "opening_balances",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_opening_balances_tenant_id_unit_id",
                schema: "komunidad",
                table: "opening_balances",
                columns: new[] { "tenant_id", "unit_id" },
                unique: true,
                filter: "flag_reason IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_unit_opening_entries_tenant_id_unit_id_opening_balance_id",
                schema: "komunidad",
                table: "unit_opening_entries",
                columns: new[] { "tenant_id", "unit_id", "opening_balance_id" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.opening_balances ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.opening_balances FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.opening_balances
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                ALTER TABLE komunidad.unit_opening_entries ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.unit_opening_entries FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.unit_opening_entries
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT, UPDATE (decided_at, decided_by, flag_reason) ON komunidad.opening_balances TO komunidad_app;
                GRANT SELECT ON komunidad.unit_opening_entries TO komunidad_app;
                ALTER TABLE komunidad.opening_balances ADD CONSTRAINT fk_opening_submitter
                    FOREIGN KEY (submitted_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.opening_balances ADD CONSTRAINT fk_opening_decider
                    FOREIGN KEY (decided_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER opening_balances_keep_history BEFORE DELETE OR TRUNCATE ON komunidad.opening_balances
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();
                CREATE TRIGGER opening_entries_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.unit_opening_entries
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_opening_balance_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    action text;
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        IF NEW.submitted_by IS DISTINCT FROM actor_id OR NEW.decided_at IS NOT NULL THEN
                            RAISE EXCEPTION 'Opening balance requires the identified submitter' USING ERRCODE = '42501';
                        END IF;
                        action := 'opening_balance.staged';
                    ELSE
                        IF OLD.decided_at IS NOT NULL OR NEW.decided_at IS NULL OR
                            NEW.decided_by IS DISTINCT FROM actor_id THEN
                            RAISE EXCEPTION 'Invalid opening balance decision' USING ERRCODE = '42501';
                        END IF;
                        IF NEW.flag_reason IS NULL THEN
                            INSERT INTO komunidad.unit_opening_entries
                                (tenant_id, unit_id, opening_balance_id, amount_centavos, as_of, posted_at)
                            VALUES (NEW.tenant_id, NEW.unit_id, NEW.id, NEW.amount_centavos, NEW.as_of, NEW.decided_at);
                            action := 'opening_balance.posted';
                        ELSE
                            action := 'opening_balance.flagged';
                        END IF;
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, action, 'opening_balance', NEW.id::text, NULL,
                        jsonb_build_object('unitId', NEW.unit_id, 'importId', NEW.import_id, 'sourceRow', NEW.source_row,
                            'sourceSha256', NEW.source_hash, 'amountCentavos', NEW.amount_centavos, 'asOf', NEW.as_of));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_opening_balance_audit() FROM PUBLIC;
                CREATE TRIGGER opening_balance_audit AFTER INSERT OR UPDATE ON komunidad.opening_balances
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_opening_balance_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Retain opening balances with a forward migration.");
        }
    }
}
