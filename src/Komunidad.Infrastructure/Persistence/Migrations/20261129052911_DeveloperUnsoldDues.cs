using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeveloperUnsoldDues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "developer_liable",
                schema: "komunidad",
                table: "dues_charge_entries",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "developer_dues_allocations",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    charge_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount_centavos = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_developer_dues_allocations", x => new { x.tenant_id, x.payment_id, x.charge_id });
                    table.CheckConstraint("ck_developer_allocation_amount", "amount_centavos BETWEEN 1 AND 9000000000000");
                    table.ForeignKey(
                        name: "FK_developer_dues_allocations_dues_charge_entries_tenant_id_un~",
                        columns: x => new { x.tenant_id, x.unit_id, x.charge_id },
                        principalSchema: "komunidad",
                        principalTable: "dues_charge_entries",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_developer_dues_allocations_office_payments_tenant_id_unit_i~",
                        columns: x => new { x.tenant_id, x.unit_id, x.payment_id },
                        principalSchema: "komunidad",
                        principalTable: "office_payments",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "developer_inventory_units",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    sold_on = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_developer_inventory_units", x => new { x.tenant_id, x.unit_id });
                    table.CheckConstraint("ck_developer_inventory_dates", "isfinite(starts_on) AND (sold_on IS NULL OR (isfinite(sold_on) AND sold_on >= starts_on))");
                    table.ForeignKey(
                        name: "FK_developer_inventory_units_developer_projects_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "developer_projects",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_developer_inventory_units_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalSchema: "komunidad",
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_developer_dues_allocations_tenant_id_unit_id_charge_id",
                schema: "komunidad",
                table: "developer_dues_allocations",
                columns: new[] { "tenant_id", "unit_id", "charge_id" });

            migrationBuilder.CreateIndex(
                name: "IX_developer_dues_allocations_tenant_id_unit_id_payment_id",
                schema: "komunidad",
                table: "developer_dues_allocations",
                columns: new[] { "tenant_id", "unit_id", "payment_id" });

            migrationBuilder.Sql("""
                CREATE INDEX ix_developer_dues_charge ON komunidad.developer_dues_allocations (tenant_id, charge_id);
                CREATE INDEX ix_developer_liable_dues ON komunidad.dues_charge_entries (tenant_id, unit_id, billing_run_id)
                    WHERE developer_liable;
                CREATE POLICY developer_inventory_officers ON komunidad.developer_projects FOR SELECT TO komunidad_app
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND EXISTS (SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = developer_projects.tenant_id
                            AND m.user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                            AND m.role IN ('Treasurer', 'PropertyManager') AND NOT m.is_revoked
                            AND m.starts_at <= statement_timestamp() AND (m.ends_at IS NULL OR m.ends_at > statement_timestamp())));

                DO $$
                DECLARE table_name text;
                BEGIN
                    FOREACH table_name IN ARRAY ARRAY['developer_inventory_units', 'developer_dues_allocations'] LOOP
                        EXECUTE format('ALTER TABLE komunidad.%I ENABLE ROW LEVEL SECURITY', table_name);
                        EXECUTE format('ALTER TABLE komunidad.%I FORCE ROW LEVEL SECURITY', table_name);
                        EXECUTE format('CREATE POLICY tenant_read ON komunidad.%I FOR SELECT
                            USING (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)', table_name);
                        EXECUTE format('GRANT SELECT, INSERT ON komunidad.%I TO komunidad_app', table_name);
                        EXECUTE format('CREATE TRIGGER preserve_developer_dues BEFORE DELETE OR TRUNCATE ON komunidad.%I
                            FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable()', table_name);
                    END LOOP;
                END; $$;
                CREATE POLICY inventory_insert ON komunidad.developer_inventory_units FOR INSERT TO komunidad_app
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND komunidad.developer_project_role(tenant_id, nullif(current_setting('app.actor_id', true), '')::uuid)
                        AND EXISTS (SELECT 1 FROM komunidad.developer_projects p WHERE p.tenant_id = developer_inventory_units.tenant_id
                            AND p.stage <> 'TurnedOver'));
                CREATE POLICY inventory_sale ON komunidad.developer_inventory_units FOR UPDATE TO komunidad_app
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND komunidad.developer_project_role(tenant_id, nullif(current_setting('app.actor_id', true), '')::uuid)
                        AND EXISTS (SELECT 1 FROM komunidad.developer_projects p WHERE p.tenant_id = developer_inventory_units.tenant_id
                            AND p.stage <> 'TurnedOver'));
                GRANT UPDATE (sold_on) ON komunidad.developer_inventory_units TO komunidad_app;

                CREATE POLICY developer_allocation_insert ON komunidad.developer_dues_allocations FOR INSERT TO komunidad_app
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND EXISTS (SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = developer_dues_allocations.tenant_id
                            AND m.user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                            AND m.role IN ('Treasurer', 'PropertyManager') AND NOT m.is_revoked
                            AND m.starts_at <= statement_timestamp() AND (m.ends_at IS NULL OR m.ends_at > statement_timestamp())));
                CREATE TRIGGER preserve_developer_allocations BEFORE UPDATE ON komunidad.developer_dues_allocations
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_developer_inventory() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE previous jsonb;
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        IF OLD.sold_on IS NOT NULL OR NEW.sold_on IS NULL THEN
                            RAISE EXCEPTION 'Invalid inventory sale change' USING ERRCODE = '23514';
                        END IF;
                        previous := jsonb_build_object('startsOn', OLD.starts_on, 'soldOn', OLD.sold_on);
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'developer_inventory.updated', 'developer_inventory_unit',
                        NEW.unit_id::text, previous, jsonb_build_object('startsOn', NEW.starts_on, 'soldOn', NEW.sold_on));
                    RETURN NEW;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_developer_inventory() FROM PUBLIC;
                CREATE TRIGGER audit_developer_inventory AFTER INSERT OR UPDATE ON komunidad.developer_inventory_units
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_developer_inventory();

                CREATE FUNCTION komunidad.capture_developer_allocation() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM komunidad.dues_charge_entries charge WHERE charge.tenant_id = NEW.tenant_id
                        AND charge.id = NEW.charge_id AND charge.developer_liable AND charge.amount_centavos >= NEW.amount_centavos)
                        OR (SELECT sum(a.amount_centavos) FROM komunidad.developer_dues_allocations a
                            WHERE a.tenant_id = NEW.tenant_id AND a.payment_id = NEW.payment_id)
                            <> (SELECT amount_centavos FROM komunidad.office_payments p
                                WHERE p.tenant_id = NEW.tenant_id AND p.id = NEW.payment_id)
                    THEN
                        RAISE EXCEPTION 'Invalid developer dues allocation' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'developer_dues.allocated', 'office_payment', NEW.payment_id::text,
                        NULL, jsonb_build_object('unitId', NEW.unit_id, 'chargeId', NEW.charge_id, 'amountCentavos', NEW.amount_centavos));
                    RETURN NEW;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_developer_allocation() FROM PUBLIC;
                CREATE CONSTRAINT TRIGGER audit_developer_allocation AFTER INSERT ON komunidad.developer_dues_allocations
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION komunidad.capture_developer_allocation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain developer billing attribution and allocations with a forward migration.");
    }
}
