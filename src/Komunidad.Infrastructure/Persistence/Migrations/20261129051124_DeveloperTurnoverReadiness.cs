using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeveloperTurnoverReadiness : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "developer_readiness_items",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requirement = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    completed = table.Column<bool>(type: "boolean", nullable: false),
                    evidence = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_developer_readiness_items", x => new { x.tenant_id, x.requirement });
                    table.CheckConstraint("ck_developer_readiness_evidence", "revision > 0 AND (NOT completed OR evidence IS NOT NULL) AND (evidence IS NULL OR (length(btrim(evidence)) BETWEEN 1 AND 500 AND evidence !~ '[[:cntrl:]]'))");
                    table.CheckConstraint("ck_developer_readiness_requirement", "requirement IN ('ReconciledRecords', 'Registration', 'Bylaws', 'Election', 'Banking', 'OpenWork', 'CommonAreas', 'VendorContracts')");
                    table.ForeignKey(
                        name: "FK_developer_readiness_items_developer_projects_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "developer_projects",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.developer_readiness_items ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.developer_readiness_items FORCE ROW LEVEL SECURITY;

                CREATE FUNCTION komunidad.can_edit_developer_readiness(project uuid) RETURNS boolean
                LANGUAGE sql STABLE SET search_path = pg_catalog, pg_temp AS $$
                    SELECT EXISTS (SELECT 1 FROM komunidad.developer_projects p
                        JOIN komunidad.memberships m ON m.tenant_id = p.tenant_id
                        WHERE p.tenant_id = project AND p.stage <> 'TurnedOver'
                            AND m.user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                            AND m.role IN ('DeveloperRepresentative', 'DeveloperTurnoverOfficer') AND NOT m.is_revoked
                            AND m.starts_at <= statement_timestamp() AND m.ends_at > statement_timestamp());
                $$;
                REVOKE ALL ON FUNCTION komunidad.can_edit_developer_readiness(uuid) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.can_edit_developer_readiness(uuid) TO komunidad_app;

                CREATE POLICY developer_readiness_reader ON komunidad.developer_readiness_items FOR SELECT TO komunidad_app
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND EXISTS (SELECT 1 FROM komunidad.developer_projects p WHERE p.tenant_id = developer_readiness_items.tenant_id));
                CREATE POLICY developer_readiness_insert ON komunidad.developer_readiness_items FOR INSERT TO komunidad_app
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND komunidad.can_edit_developer_readiness(tenant_id));
                CREATE POLICY developer_readiness_edit ON komunidad.developer_readiness_items FOR UPDATE TO komunidad_app
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND komunidad.can_edit_developer_readiness(tenant_id));
                GRANT SELECT, INSERT ON komunidad.developer_readiness_items TO komunidad_app;
                GRANT UPDATE (completed, evidence, updated_at, revision) ON komunidad.developer_readiness_items TO komunidad_app;
                CREATE TRIGGER preserve_developer_readiness BEFORE DELETE OR TRUNCATE ON komunidad.developer_readiness_items
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_developer_readiness() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    previous jsonb;
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        IF NEW.revision <> OLD.revision + 1 THEN
                            RAISE EXCEPTION 'Invalid readiness revision' USING ERRCODE = '23514';
                        END IF;
                        previous := jsonb_build_object('completed', OLD.completed, 'revision', OLD.revision);
                    ELSIF NEW.revision <> 1 THEN
                        RAISE EXCEPTION 'Invalid initial readiness revision' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'developer_readiness.updated', 'developer_readiness_item',
                        NEW.requirement, previous, jsonb_build_object('completed', NEW.completed, 'revision', NEW.revision));
                    RETURN NEW;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_developer_readiness() FROM PUBLIC;
                CREATE TRIGGER audit_developer_readiness AFTER INSERT OR UPDATE ON komunidad.developer_readiness_items
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_developer_readiness();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain turnover readiness records with a forward migration.");
    }
}
