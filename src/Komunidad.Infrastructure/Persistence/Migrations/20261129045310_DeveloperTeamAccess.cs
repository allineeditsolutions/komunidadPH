using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeveloperTeamAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_membership_role",
                schema: "komunidad",
                table: "memberships");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invitation_purpose",
                schema: "komunidad",
                table: "invitations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invitation_role",
                schema: "komunidad",
                table: "invitations");

            migrationBuilder.AddCheckConstraint(
                name: "ck_membership_role",
                schema: "komunidad",
                table: "memberships",
                sql: "role IN ('AssociationAdmin', 'Treasurer', 'BuildingAdministrator', 'AdminStaff', 'BoardMember', 'AuditCommittee', 'PropertyManager', 'DeveloperRepresentative', 'Support', 'Owner', 'AuthorizedRepresentative', 'Resident', 'Guard', 'Vendor') OR role IN ('DeveloperProjectManager', 'DeveloperTurnoverOfficer', 'DeveloperAccounting', 'DeveloperCustomerCare')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invitation_purpose",
                schema: "komunidad",
                table: "invitations",
                sql: "(issued_by IS NOT NULL AND purpose IN ('onboarding', 'officer_turnover', 'role_change') AND role NOT IN ('DeveloperProjectManager', 'DeveloperTurnoverOfficer', 'DeveloperAccounting', 'DeveloperCustomerCare')) OR (issued_by IS NOT NULL AND purpose = 'developer_team' AND role IN ('DeveloperProjectManager', 'DeveloperTurnoverOfficer', 'DeveloperAccounting', 'DeveloperCustomerCare')) OR (issued_by IS NULL AND purpose = 'association_bootstrap' AND role = 'AssociationAdmin')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invitation_role",
                schema: "komunidad",
                table: "invitations",
                sql: "role IN ('AssociationAdmin', 'Treasurer', 'BuildingAdministrator', 'AdminStaff', 'BoardMember', 'AuditCommittee', 'PropertyManager', 'DeveloperRepresentative', 'Owner', 'Resident', 'Guard', 'AuthorizedRepresentative') OR role IN ('DeveloperProjectManager', 'DeveloperTurnoverOfficer', 'DeveloperAccounting', 'DeveloperCustomerCare')");

            migrationBuilder.Sql("""
                CREATE FUNCTION komunidad.developer_portfolio_role(role text) RETURNS boolean
                LANGUAGE sql IMMUTABLE SET search_path = pg_catalog, pg_temp AS $$
                    SELECT role IN ('DeveloperRepresentative', 'DeveloperProjectManager', 'DeveloperTurnoverOfficer',
                        'DeveloperAccounting', 'DeveloperCustomerCare');
                $$;
                REVOKE ALL ON FUNCTION komunidad.developer_portfolio_role(text) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.developer_portfolio_role(text) TO komunidad_app;

                DROP INDEX komunidad.ix_memberships_developer_portfolio;
                CREATE INDEX ix_memberships_developer_portfolio ON komunidad.memberships (user_id, tenant_id)
                    WHERE komunidad.developer_portfolio_role(role) AND NOT is_revoked;
                ALTER POLICY developer_portfolio_discovery ON komunidad.memberships
                    USING (nullif(current_setting('app.tenant_id', true), '') IS NULL
                        AND current_setting('app.developer_discovery', true) = 'on'
                        AND user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                        AND komunidad.developer_portfolio_role(role) AND NOT is_revoked
                        AND starts_at <= statement_timestamp() AND ends_at > statement_timestamp());
                CREATE OR REPLACE FUNCTION komunidad.developer_association_ids() RETURNS SETOF uuid
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    account uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                BEGIN
                    IF account IS NULL OR nullif(current_setting('app.tenant_id', true), '') IS NOT NULL THEN RETURN; END IF;
                    PERFORM set_config('app.developer_discovery', 'on', true);
                    RETURN QUERY SELECT DISTINCT m.tenant_id FROM komunidad.memberships m
                        WHERE m.user_id = account AND komunidad.developer_portfolio_role(m.role) AND NOT m.is_revoked
                            AND m.starts_at <= statement_timestamp() AND m.ends_at > statement_timestamp()
                        ORDER BY m.tenant_id;
                    PERFORM set_config('app.developer_discovery', '', true);
                END; $$;

                CREATE POLICY developer_staff_reads ON komunidad.developer_projects FOR SELECT
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid AND stage <> 'TurnedOver'
                        AND EXISTS (SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = developer_projects.tenant_id
                            AND m.user_id = nullif(current_setting('app.actor_id', true), '')::uuid AND NOT m.is_revoked
                            AND komunidad.developer_portfolio_role(m.role)
                            AND m.starts_at <= statement_timestamp() AND m.ends_at > statement_timestamp()));
                CREATE POLICY developer_team_term_lookup ON komunidad.developer_projects FOR SELECT TO komunidad_migrator
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND current_setting('app.developer_team_check', true) = 'on');
                CREATE FUNCTION komunidad.developer_team_term(leader uuid) RETURNS timestamptz
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    tenant uuid := nullif(current_setting('app.tenant_id', true), '')::uuid;
                    appointment_end timestamptz;
                BEGIN
                    IF tenant IS NULL OR leader IS NULL OR nullif(current_setting('app.actor_id', true), '') IS NULL THEN
                        RETURN NULL;
                    END IF;
                    PERFORM set_config('app.developer_team_check', 'on', true);
                    SELECT m.ends_at INTO appointment_end FROM komunidad.memberships m
                        JOIN komunidad.developer_projects p ON p.tenant_id = m.tenant_id
                        WHERE m.tenant_id = tenant AND m.user_id = leader AND m.role = 'DeveloperRepresentative'
                            AND NOT m.is_revoked AND m.starts_at <= statement_timestamp() AND m.ends_at > statement_timestamp()
                            AND p.stage <> 'TurnedOver';
                    PERFORM set_config('app.developer_team_check', '', true);
                    RETURN appointment_end;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.developer_team_term(uuid) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.developer_team_term(uuid) TO komunidad_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain project staff invitations and access history with a forward migration.");
    }
}
