using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BillableSpacesAndRateInputs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "dues_class",
                schema: "komunidad",
                table: "units",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "share_weight",
                schema: "komunidad",
                table: "units",
                type: "numeric(14,4)",
                precision: 14,
                scale: 4,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "billable_spaces",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    area_sqm = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    rate_class = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_billable_spaces", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_billable_space_area", "area_sqm > 0");
                    table.CheckConstraint("ck_billable_space_code", "code ~ '^[A-Z0-9][A-Z0-9 ._-]{0,63}$'");
                    table.CheckConstraint("ck_billable_space_kind", "kind IN ('Parking', 'Storage', 'Other')");
                    table.CheckConstraint("ck_billable_space_rate_class", "rate_class ~ '^[A-Z0-9][A-Z0-9 ._-]{0,63}$'");
                    table.ForeignKey(
                        name: "FK_billable_spaces_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalSchema: "komunidad",
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_unit_dues_class",
                schema: "komunidad",
                table: "units",
                sql: "dues_class ~ '^[A-Z0-9][A-Z0-9 ._-]{0,63}$'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_unit_share_weight",
                schema: "komunidad",
                table: "units",
                sql: "share_weight > 0");

            migrationBuilder.CreateIndex(
                name: "IX_billable_spaces_tenant_id_unit_id_code",
                schema: "komunidad",
                table: "billable_spaces",
                columns: new[] { "tenant_id", "unit_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_billable_spaces_tenant_id_unit_id_sequence",
                schema: "komunidad",
                table: "billable_spaces",
                columns: new[] { "tenant_id", "unit_id", "sequence" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.billable_spaces ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.billable_spaces FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.billable_spaces
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT, UPDATE (kind, area_sqm, rate_class, active) ON komunidad.billable_spaces TO komunidad_app;
                GRANT UPDATE (dues_class, share_weight) ON komunidad.units TO komunidad_app;
                CREATE TRIGGER billable_space_keep_history BEFORE DELETE OR TRUNCATE ON komunidad.billable_spaces
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_unit_rate_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF TG_TABLE_NAME = 'units' THEN
                        PERFORM komunidad.append_audit(NEW.tenant_id, 'unit.rate_inputs_updated', 'unit', NEW.id::text,
                            jsonb_build_object('duesClass', OLD.dues_class, 'shareWeight', OLD.share_weight),
                            jsonb_build_object('duesClass', NEW.dues_class, 'shareWeight', NEW.share_weight));
                    ELSE
                        PERFORM komunidad.append_audit(NEW.tenant_id,
                            CASE WHEN TG_OP = 'INSERT' THEN 'billable_space.created' ELSE 'billable_space.updated' END,
                            'billable_space', NEW.id::text,
                            CASE WHEN TG_OP = 'UPDATE' THEN jsonb_build_object('kind', OLD.kind, 'areaSqm', OLD.area_sqm,
                                'rateClass', OLD.rate_class, 'active', OLD.active) END,
                            jsonb_build_object('unitId', NEW.unit_id, 'kind', NEW.kind, 'areaSqm', NEW.area_sqm,
                                'rateClass', NEW.rate_class, 'active', NEW.active));
                    END IF;
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_unit_rate_audit() FROM PUBLIC;
                DROP TRIGGER unit_property_audit ON komunidad.units;
                CREATE TRIGGER unit_property_audit AFTER UPDATE OF property_node_id, area_sqm, bill_to_occupancy_id ON komunidad.units
                    FOR EACH ROW WHEN (OLD.* IS DISTINCT FROM NEW.*) EXECUTE FUNCTION komunidad.capture_property_audit();
                CREATE TRIGGER unit_rate_inputs_audit AFTER UPDATE OF dues_class, share_weight ON komunidad.units
                    FOR EACH ROW WHEN (OLD.dues_class IS DISTINCT FROM NEW.dues_class OR OLD.share_weight IS DISTINCT FROM NEW.share_weight)
                    EXECUTE FUNCTION komunidad.capture_unit_rate_audit();
                CREATE TRIGGER billable_space_audit AFTER INSERT ON komunidad.billable_spaces
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_unit_rate_audit();
                CREATE TRIGGER billable_space_update_audit AFTER UPDATE ON komunidad.billable_spaces
                    FOR EACH ROW WHEN (OLD.* IS DISTINCT FROM NEW.*) EXECUTE FUNCTION komunidad.capture_unit_rate_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Retain billable space and rate input history with a forward migration.");
        }
    }
}
