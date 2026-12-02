using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Komunidad.Infrastructure.Persistence.Migrations;

[DbContext(typeof(KomunidadDbContext))]
[Migration("20261128002156_CollectionsReportAudit")]
public sealed class CollectionsReportAudit : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION komunidad.record_collections_export(report_year integer, report_through date, generated_at timestamptz)
        RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
        DECLARE
            tenant uuid := nullif(current_setting('app.tenant_id', true), '')::uuid;
            actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
            local_date date := (generated_at AT TIME ZONE 'Asia/Manila')::date;
        BEGIN
            IF tenant IS NULL OR actor_id IS NULL OR NOT EXISTS (
                SELECT 1 FROM komunidad.memberships
                WHERE tenant_id = tenant AND user_id = actor_id AND role IN ('Treasurer', 'BoardMember', 'AuditCommittee')
                    AND NOT is_revoked AND starts_at <= generated_at AND (ends_at IS NULL OR ends_at > generated_at)
            ) THEN RAISE EXCEPTION 'Collections export requires an active reporting officer' USING ERRCODE = '42501'; END IF;
            IF report_year IS NULL OR local_date IS NULL OR report_year < 2000 OR report_year > extract(year FROM local_date) THEN
                RAISE EXCEPTION 'Invalid collections report year' USING ERRCODE = '23514';
            END IF;
            IF report_through IS DISTINCT FROM least(local_date, make_date(report_year, 12, 31)) THEN
                RAISE EXCEPTION 'Invalid collections report date' USING ERRCODE = '23514';
            END IF;
            PERFORM komunidad.append_audit(tenant, 'finance_report.exported', 'finance_report', report_year::text, NULL,
                jsonb_build_object('report', 'collections_csv', 'year', report_year, 'through', report_through, 'generatedAt', generated_at));
        END; $$;
        REVOKE ALL ON FUNCTION komunidad.record_collections_export(integer, date, timestamptz) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION komunidad.record_collections_export(integer, date, timestamptz) TO komunidad_app;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        "DROP FUNCTION komunidad.record_collections_export(integer, date, timestamptz)");
}
