using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PropertyOccupancyFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "area_sqm",
                schema: "komunidad",
                table: "units",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "bill_to_occupancy_id",
                schema: "komunidad",
                table: "units",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "property_node_id",
                schema: "komunidad",
                table: "units",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "property_nodes",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_property_nodes", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_property_node_code", "code ~ '^[A-Z0-9][A-Z0-9 ._-]{0,63}$'");
                    table.CheckConstraint("ck_property_node_kind", "kind IN ('Phase','Block','Building','Tower','Floor')");
                    table.ForeignKey(
                        name: "FK_property_nodes_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_property_nodes_property_nodes_tenant_id_parent_id",
                        columns: x => new { x.tenant_id, x.parent_id },
                        principalSchema: "komunidad",
                        principalTable: "property_nodes",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "property_people",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_property_people", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_property_person_kind", "kind IN ('Individual','Corporate')");
                    table.CheckConstraint("ck_property_person_name", "length(btrim(name)) > 0");
                    table.ForeignKey(
                        name: "FK_property_people_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "unit_occupancies",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    relation = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_unit_occupancies", x => new { x.tenant_id, x.id });
                    table.UniqueConstraint("AK_unit_occupancies_tenant_id_unit_id_id", x => new { x.tenant_id, x.unit_id, x.id });
                    table.CheckConstraint("ck_unit_occupancy_dates", "isfinite(starts_on) AND ((ends_on IS NULL AND relation <> 'Tenant') OR\n    (ends_on IS NOT NULL AND isfinite(ends_on) AND ends_on > starts_on))");
                    table.CheckConstraint("ck_unit_occupancy_relation", "relation IN ('Owner','CoOwner','Tenant','Household')");
                    table.ForeignKey(
                        name: "FK_unit_occupancies_property_people_tenant_id_person_id",
                        columns: x => new { x.tenant_id, x.person_id },
                        principalSchema: "komunidad",
                        principalTable: "property_people",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_unit_occupancies_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalSchema: "komunidad",
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_units_tenant_id_id_bill_to_occupancy_id",
                schema: "komunidad",
                table: "units",
                columns: new[] { "tenant_id", "id", "bill_to_occupancy_id" });

            migrationBuilder.CreateIndex(
                name: "IX_units_tenant_id_property_node_id",
                schema: "komunidad",
                table: "units",
                columns: new[] { "tenant_id", "property_node_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_unit_area",
                schema: "komunidad",
                table: "units",
                sql: "area_sqm > 0");

            migrationBuilder.CreateIndex(
                name: "IX_property_nodes_tenant_id_kind_code",
                schema: "komunidad",
                table: "property_nodes",
                columns: new[] { "tenant_id", "kind", "code" },
                unique: true,
                filter: "parent_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_property_nodes_tenant_id_parent_id_kind_code",
                schema: "komunidad",
                table: "property_nodes",
                columns: new[] { "tenant_id", "parent_id", "kind", "code" },
                unique: true,
                filter: "parent_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_property_nodes_tenant_id_sequence",
                schema: "komunidad",
                table: "property_nodes",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_unit_occupancies_tenant_id_person_id",
                schema: "komunidad",
                table: "unit_occupancies",
                columns: new[] { "tenant_id", "person_id" });

            migrationBuilder.CreateIndex(
                name: "IX_unit_occupancies_tenant_id_unit_id_sequence",
                schema: "komunidad",
                table: "unit_occupancies",
                columns: new[] { "tenant_id", "unit_id", "sequence" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_units_property_nodes_tenant_id_property_node_id",
                schema: "komunidad",
                table: "units",
                columns: new[] { "tenant_id", "property_node_id" },
                principalSchema: "komunidad",
                principalTable: "property_nodes",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_units_unit_occupancies_tenant_id_id_bill_to_occupancy_id",
                schema: "komunidad",
                table: "units",
                columns: new[] { "tenant_id", "id", "bill_to_occupancy_id" },
                principalSchema: "komunidad",
                principalTable: "unit_occupancies",
                principalColumns: new[] { "tenant_id", "unit_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                DO $$
                DECLARE table_name text;
                BEGIN
                    FOREACH table_name IN ARRAY ARRAY['property_nodes', 'property_people', 'unit_occupancies'] LOOP
                        EXECUTE format('ALTER TABLE komunidad.%I ENABLE ROW LEVEL SECURITY', table_name);
                        EXECUTE format('ALTER TABLE komunidad.%I FORCE ROW LEVEL SECURITY', table_name);
                        EXECUTE format('CREATE POLICY tenant_isolation ON komunidad.%I
                            USING (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)
                            WITH CHECK (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)', table_name);
                        EXECUTE format('GRANT SELECT, INSERT ON komunidad.%I TO komunidad_app', table_name);
                    END LOOP;
                END; $$;
                GRANT UPDATE (property_node_id, area_sqm, bill_to_occupancy_id) ON komunidad.units TO komunidad_app;
                GRANT UPDATE (ends_on) ON komunidad.unit_occupancies TO komunidad_app;
                CREATE TRIGGER property_node_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.property_nodes
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();
                CREATE TRIGGER property_person_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.property_people
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();
                CREATE TRIGGER occupancy_immutable BEFORE DELETE OR TRUNCATE ON komunidad.unit_occupancies
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_property_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF TG_TABLE_NAME = 'property_nodes' THEN
                        PERFORM komunidad.append_audit(NEW.tenant_id, 'property_node.created', 'property_node', NEW.id::text,
                            NULL, jsonb_build_object('kind', NEW.kind, 'parentId', NEW.parent_id));
                    ELSIF TG_TABLE_NAME = 'unit_occupancies' THEN
                        IF TG_OP = 'UPDATE' AND (NEW.ends_on IS NULL OR NEW.ends_on > OLD.ends_on) THEN
                            RAISE EXCEPTION 'Occupancy terms may only be shortened' USING ERRCODE = '42501';
                        END IF;
                        PERFORM komunidad.append_audit(NEW.tenant_id,
                            CASE WHEN TG_OP = 'INSERT' THEN 'occupancy.recorded' ELSE 'occupancy.ended' END,
                            'unit_occupancy', NEW.id::text,
                            CASE WHEN TG_OP = 'UPDATE' THEN jsonb_build_object('endsOn', OLD.ends_on) END,
                            jsonb_build_object('unitId', NEW.unit_id, 'personId', NEW.person_id, 'relation', NEW.relation,
                                'startsOn', NEW.starts_on, 'endsOn', NEW.ends_on));
                    ELSE
                        PERFORM komunidad.append_audit(NEW.tenant_id, 'unit.property_updated', 'unit', NEW.id::text,
                            jsonb_build_object('propertyNodeId', OLD.property_node_id, 'areaSqm', OLD.area_sqm,
                                'billToOccupancyId', OLD.bill_to_occupancy_id),
                            jsonb_build_object('propertyNodeId', NEW.property_node_id, 'areaSqm', NEW.area_sqm,
                                'billToOccupancyId', NEW.bill_to_occupancy_id));
                    END IF;
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_property_audit() FROM PUBLIC;
                CREATE TRIGGER property_node_audit AFTER INSERT ON komunidad.property_nodes
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_property_audit();
                CREATE TRIGGER occupancy_audit AFTER INSERT OR UPDATE ON komunidad.unit_occupancies
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_property_audit();
                CREATE TRIGGER unit_property_audit AFTER UPDATE ON komunidad.units
                    FOR EACH ROW WHEN (OLD.* IS DISTINCT FROM NEW.*) EXECUTE FUNCTION komunidad.capture_property_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Retain property and occupancy history with a forward migration.");
        }
    }
}
