using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PropertyWorkbookImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "property_imports",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    unit_count = table.Column<int>(type: "integer", nullable: false),
                    occupancy_count = table.Column<int>(type: "integer", nullable: false),
                    imported_by = table.Column<Guid>(type: "uuid", nullable: false),
                    imported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_property_imports", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_property_import_counts", "unit_count BETWEEN 0 AND 1000 AND occupancy_count BETWEEN 0 AND 1000 AND unit_count + occupancy_count > 0");
                    table.CheckConstraint("ck_property_import_hash", "source_hash ~ '^[0-9a-f]{64}$'");
                    table.ForeignKey(
                        name: "FK_property_imports_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_property_imports_tenant_id_source_hash",
                schema: "komunidad",
                table: "property_imports",
                columns: new[] { "tenant_id", "source_hash" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.property_imports ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.property_imports FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.property_imports
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.property_imports TO komunidad_app;
                ALTER TABLE komunidad.property_imports ADD CONSTRAINT fk_property_import_actor
                    FOREIGN KEY (imported_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER property_import_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.property_imports
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_property_import_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NEW.imported_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid THEN
                        RAISE EXCEPTION 'Property imports require the identified actor' USING ERRCODE = '42501';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'property_import.committed', 'property_import', NEW.id::text,
                        NULL, jsonb_build_object('sourceSha256', NEW.source_hash, 'units', NEW.unit_count,
                            'occupancies', NEW.occupancy_count));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_property_import_audit() FROM PUBLIC;
                CREATE TRIGGER property_import_audit AFTER INSERT ON komunidad.property_imports
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_property_import_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Retain property import history with a forward migration.");
        }
    }
}
