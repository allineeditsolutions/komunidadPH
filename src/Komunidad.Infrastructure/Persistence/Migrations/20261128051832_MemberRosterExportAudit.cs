using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Komunidad.Infrastructure.Persistence.Migrations;

[DbContext(typeof(KomunidadDbContext))]
[Migration("20261128051832_MemberRosterExportAudit")]
public sealed class MemberRosterExportAudit : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION komunidad.record_member_roster_export(report_date date, generated_at timestamptz, row_count integer)
        RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
        DECLARE
            tenant uuid := nullif(current_setting('app.tenant_id', true), '')::uuid;
            actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
        BEGIN
            IF tenant IS NULL OR actor_id IS NULL OR NOT EXISTS (
                SELECT 1 FROM komunidad.memberships m
                JOIN komunidad.associations a ON a.tenant_id = m.tenant_id
                WHERE m.tenant_id = tenant AND m.user_id = actor_id AND m.role = 'BoardMember'
                    AND a.association_type = 'Hoa' AND NOT m.is_revoked AND m.starts_at <= generated_at
                    AND (m.ends_at IS NULL OR m.ends_at > generated_at)
            ) THEN RAISE EXCEPTION 'Member roster export requires an active HOA board member' USING ERRCODE = '42501'; END IF;
            IF report_date IS DISTINCT FROM (generated_at AT TIME ZONE 'Asia/Manila')::date
                OR row_count IS NULL OR row_count < 0 THEN
                RAISE EXCEPTION 'Invalid member roster export metadata' USING ERRCODE = '23514';
            END IF;
            PERFORM komunidad.append_audit(tenant, 'finance_report.exported', 'finance_report', report_date::text, NULL,
                jsonb_build_object('report', 'member_roster_csv', 'asOf', report_date, 'rowCount', row_count, 'generatedAt', generated_at));
        END; $$;
        REVOKE ALL ON FUNCTION komunidad.record_member_roster_export(date, timestamptz, integer) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION komunidad.record_member_roster_export(date, timestamptz, integer) TO komunidad_app;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        "DROP FUNCTION komunidad.record_member_roster_export(date, timestamptz, integer)");
}
