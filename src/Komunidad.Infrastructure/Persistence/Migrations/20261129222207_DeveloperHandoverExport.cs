using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Komunidad.Infrastructure.Persistence.Migrations;

[DbContext(typeof(KomunidadDbContext))]
[Migration("20261129222207_DeveloperHandoverExport")]
public sealed class DeveloperHandoverExport : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE POLICY developer_handover_officers ON komunidad.developer_projects FOR SELECT
            USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                AND EXISTS (SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = developer_projects.tenant_id
                    AND m.user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                    AND m.role IN ('AssociationAdmin', 'BoardMember', 'Treasurer', 'AuditCommittee') AND NOT m.is_revoked
                    AND m.starts_at <= statement_timestamp() AND (m.ends_at IS NULL OR m.ends_at > statement_timestamp())));

        CREATE FUNCTION komunidad.record_developer_handover_export(snapshot_at timestamptz, exported_at timestamptz, digest text)
        RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
        DECLARE
            tenant uuid := nullif(current_setting('app.tenant_id', true), '')::uuid;
            actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
        BEGIN
            IF snapshot_at IS NULL OR exported_at IS NULL OR NOT isfinite(snapshot_at) OR NOT isfinite(exported_at)
                OR snapshot_at > exported_at OR digest IS NULL OR digest !~ '^[a-f0-9]{64}$' THEN
                RAISE EXCEPTION 'Invalid handover export metadata' USING ERRCODE = '23514';
            END IF;
            IF tenant IS NULL OR actor_id IS NULL OR NOT EXISTS (
                SELECT 1 FROM komunidad.developer_projects p
                JOIN komunidad.memberships m ON m.tenant_id = p.tenant_id
                WHERE p.tenant_id = tenant AND m.user_id = actor_id AND NOT m.is_revoked
                    AND m.starts_at <= exported_at AND (m.ends_at IS NULL OR m.ends_at > exported_at)
                    AND (m.role IN ('AssociationAdmin', 'BoardMember', 'Treasurer', 'AuditCommittee') OR
                        (p.stage <> 'TurnedOver' AND m.role IN ('DeveloperRepresentative', 'DeveloperTurnoverOfficer')))
            ) THEN
                RAISE EXCEPTION 'Handover export requires current project access' USING ERRCODE = '42501';
            END IF;
            PERFORM komunidad.append_audit(tenant, 'developer_handover.exported', 'developer_project', tenant::text, NULL,
                jsonb_build_object('snapshotAt', snapshot_at, 'exportedAt', exported_at, 'archiveSha256', digest));
        END; $$;
        REVOKE ALL ON FUNCTION komunidad.record_developer_handover_export(timestamptz, timestamptz, text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION komunidad.record_developer_handover_export(timestamptz, timestamptz, text) TO komunidad_app;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION komunidad.record_developer_handover_export(timestamptz, timestamptz, text);
        DROP POLICY developer_handover_officers ON komunidad.developer_projects;
        """);
}
