using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Komunidad.Infrastructure.Persistence.Migrations;

[DbContext(typeof(KomunidadDbContext))]
[Migration("20261126003000_AuditAssociationDiscovery")]
public sealed class AuditAssociationDiscovery : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE komunidad.audit_association_targets (
            tenant_id uuid PRIMARY KEY REFERENCES komunidad.associations(tenant_id) ON UPDATE CASCADE ON DELETE CASCADE
        );

        -- Backfill before enabling the insert trigger. The migration transaction holds the write lock
        -- until the trigger is installed and the temporary migrator-only policy is gone.
        LOCK TABLE komunidad.associations IN SHARE ROW EXCLUSIVE MODE;
        CREATE POLICY audit_discovery_backfill ON komunidad.associations FOR SELECT TO komunidad_migrator USING (true);
        INSERT INTO komunidad.audit_association_targets (tenant_id)
            SELECT tenant_id FROM komunidad.associations;
        DROP POLICY audit_discovery_backfill ON komunidad.associations;

        CREATE FUNCTION komunidad.register_audit_association() RETURNS trigger
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
        BEGIN
            INSERT INTO komunidad.audit_association_targets (tenant_id) VALUES (NEW.tenant_id);
            RETURN NULL;
        END;
        $$;
        REVOKE ALL ON FUNCTION komunidad.register_audit_association() FROM PUBLIC;
        CREATE TRIGGER register_audit_association AFTER INSERT ON komunidad.associations
            FOR EACH ROW EXECUTE FUNCTION komunidad.register_audit_association();
        GRANT SELECT ON komunidad.audit_association_targets TO komunidad_app;
        """);

    protected override void Down(MigrationBuilder migrationBuilder)
        => throw new NotSupportedException("Use a forward migration to change audit association discovery.");
}
