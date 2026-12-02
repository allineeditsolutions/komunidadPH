using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Komunidad.Infrastructure.Persistence.Migrations;

[DbContext(typeof(KomunidadDbContext))]
[Migration("20261129000801_PropertyManagerPortfolio")]
public sealed class PropertyManagerPortfolio : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE INDEX ix_memberships_property_manager_portfolio
            ON komunidad.memberships (user_id, tenant_id)
            WHERE role = 'PropertyManager' AND NOT is_revoked;

        CREATE POLICY property_manager_portfolio_discovery ON komunidad.memberships FOR SELECT TO komunidad_migrator
            USING (nullif(current_setting('app.tenant_id', true), '') IS NULL
                AND current_setting('app.portfolio_discovery', true) = 'on'
                AND user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                AND role = 'PropertyManager' AND NOT is_revoked
                AND starts_at <= statement_timestamp() AND ends_at > statement_timestamp());

        CREATE FUNCTION komunidad.managed_association_ids() RETURNS SETOF uuid
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
        DECLARE
            account uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
        BEGIN
            IF account IS NULL OR nullif(current_setting('app.tenant_id', true), '') IS NOT NULL THEN RETURN; END IF;
            PERFORM set_config('app.portfolio_discovery', 'on', true);
            RETURN QUERY SELECT m.tenant_id FROM komunidad.memberships m
                WHERE m.user_id = account AND m.role = 'PropertyManager' AND NOT m.is_revoked
                    AND m.starts_at <= statement_timestamp() AND m.ends_at > statement_timestamp()
                ORDER BY m.tenant_id;
            PERFORM set_config('app.portfolio_discovery', '', true);
        END;
        $$;
        REVOKE ALL ON FUNCTION komunidad.managed_association_ids() FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION komunidad.managed_association_ids() TO komunidad_app;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION komunidad.managed_association_ids();
        DROP POLICY property_manager_portfolio_discovery ON komunidad.memberships;
        DROP INDEX komunidad.ix_memberships_property_manager_portfolio;
        """);
}
