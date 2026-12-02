using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BoardResolutionEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "setting_resolutions",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content = table.Column<byte[]>(type: "bytea", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_setting_resolutions", x => new { x.tenant_id, x.version_id });
                    table.CheckConstraint("ck_setting_resolution_content", "octet_length(content) BETWEEN 6 AND 5242880 AND substring(content FROM 1 FOR 5) = decode('255044462d', 'hex')");
                    table.CheckConstraint("ck_setting_resolution_hash", "sha256 = encode(sha256(content), 'hex')");
                    table.ForeignKey(
                        name: "FK_setting_resolutions_setting_decisions_tenant_id_version_id",
                        columns: x => new { x.tenant_id, x.version_id },
                        principalSchema: "komunidad",
                        principalTable: "setting_decisions",
                        principalColumns: new[] { "tenant_id", "version_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.setting_resolutions ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.setting_resolutions FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.setting_resolutions
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.setting_resolutions TO komunidad_app;
                CREATE TRIGGER settings_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.setting_resolutions
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_setting_resolution_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM komunidad.setting_decisions AS decision
                        JOIN komunidad.setting_versions AS version
                            ON version.tenant_id = decision.tenant_id AND version.id = decision.version_id
                        WHERE decision.tenant_id = NEW.tenant_id AND decision.version_id = NEW.version_id
                            AND version.layer = 3 AND decision.approved
                            AND decision.decided_by = nullif(current_setting('app.actor_id', true), '')::uuid
                    ) THEN
                        RAISE EXCEPTION 'Resolution evidence requires the identified approving officer' USING ERRCODE = '42501';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'settings.resolution_attached', 'setting_version',
                        NEW.version_id::text, NULL, jsonb_build_object('sha256', NEW.sha256, 'bytes', octet_length(NEW.content)));
                    RETURN NULL;
                END;
                $$;
                REVOKE ALL ON FUNCTION komunidad.capture_setting_resolution_audit() FROM PUBLIC;
                CREATE TRIGGER setting_resolution_audit AFTER INSERT ON komunidad.setting_resolutions
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_setting_resolution_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Retain resolution evidence with a forward migration.");
        }
    }
}
