using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeveloperProjectProvisioning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "developer_projects",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_association_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provisioned_by = table.Column<Guid>(type: "uuid", nullable: false),
                    town = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    planned_units = table.Column<int>(type: "integer", nullable: false),
                    phases = table.Column<int>(type: "integer", nullable: false),
                    target_turnover = table.Column<DateOnly>(type: "date", nullable: false),
                    stage = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_developer_projects", x => x.tenant_id);
                    table.CheckConstraint("ck_developer_project_lifecycle", "target_turnover BETWEEN DATE '1900-01-01' AND DATE '9998-12-31' AND revision >= 0 AND stage IN ('Selling', 'FirstMoveIns', 'AssociationOrganized', 'TurnoverPreparation', 'TurnedOver')");
                    table.CheckConstraint("ck_developer_project_size", "length(btrim(town)) BETWEEN 1 AND 120 AND planned_units BETWEEN 1 AND 1000000 AND phases BETWEEN 1 AND 1000 AND phases <= planned_units");
                    table.CheckConstraint("ck_developer_project_source", "source_association_id <> tenant_id");
                    table.ForeignKey(
                        name: "FK_developer_projects_associations_source_association_id",
                        column: x => x.source_association_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_developer_projects_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_developer_projects_source_association_id",
                schema: "komunidad",
                table: "developer_projects",
                column: "source_association_id");

            migrationBuilder.Sql("""
                CREATE INDEX ix_memberships_developer_portfolio ON komunidad.memberships (user_id, tenant_id)
                    WHERE role = 'DeveloperRepresentative' AND NOT is_revoked;
                CREATE POLICY developer_portfolio_discovery ON komunidad.memberships FOR SELECT TO komunidad_migrator
                    USING (nullif(current_setting('app.tenant_id', true), '') IS NULL
                        AND current_setting('app.developer_discovery', true) = 'on'
                        AND user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                        AND role = 'DeveloperRepresentative' AND NOT is_revoked
                        AND starts_at <= statement_timestamp() AND ends_at > statement_timestamp());

                CREATE FUNCTION komunidad.developer_association_ids() RETURNS SETOF uuid
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    account uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                BEGIN
                    IF account IS NULL OR nullif(current_setting('app.tenant_id', true), '') IS NOT NULL THEN RETURN; END IF;
                    PERFORM set_config('app.developer_discovery', 'on', true);
                    RETURN QUERY SELECT m.tenant_id FROM komunidad.memberships m
                        WHERE m.user_id = account AND m.role = 'DeveloperRepresentative' AND NOT m.is_revoked
                            AND m.starts_at <= statement_timestamp() AND m.ends_at > statement_timestamp()
                        ORDER BY m.tenant_id;
                    PERFORM set_config('app.developer_discovery', '', true);
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.developer_association_ids() FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.developer_association_ids() TO komunidad_app;

                CREATE FUNCTION komunidad.developer_project_role(project uuid, account uuid) RETURNS boolean
                LANGUAGE sql STABLE SET search_path = pg_catalog, pg_temp AS $$
                    SELECT EXISTS (SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = project
                        AND m.user_id = account AND m.role = 'DeveloperRepresentative' AND NOT m.is_revoked
                        AND m.starts_at <= statement_timestamp() AND m.ends_at > statement_timestamp());
                $$;
                REVOKE ALL ON FUNCTION komunidad.developer_project_role(uuid, uuid) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.developer_project_role(uuid, uuid) TO komunidad_app;

                ALTER TABLE komunidad.developer_projects ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.developer_projects FORCE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.developer_projects ADD CONSTRAINT fk_developer_project_provisioned_by
                    FOREIGN KEY (provisioned_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE POLICY developer_project_reader ON komunidad.developer_projects FOR SELECT
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND komunidad.developer_project_role(tenant_id, nullif(current_setting('app.actor_id', true), '')::uuid));
                CREATE POLICY developer_project_editor ON komunidad.developer_projects FOR UPDATE
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND komunidad.developer_project_role(tenant_id, nullif(current_setting('app.actor_id', true), '')::uuid));
                CREATE POLICY developer_project_provisioner ON komunidad.developer_projects FOR INSERT TO komunidad_migrator
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND current_setting('app.developer_provisioning', true) = 'on'
                        AND provisioned_by = nullif(current_setting('app.actor_id', true), '')::uuid);
                GRANT SELECT ON komunidad.developer_projects TO komunidad_app;
                GRANT UPDATE (town, planned_units, phases, target_turnover, stage, revision) ON komunidad.developer_projects TO komunidad_app;
                CREATE TRIGGER preserve_developer_projects BEFORE DELETE OR TRUNCATE ON komunidad.developer_projects
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_developer_project() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    previous jsonb;
                    action text;
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        IF NEW.stage <> 'Selling' OR NEW.revision <> 0 THEN
                            RAISE EXCEPTION 'Invalid initial project stage' USING ERRCODE = '23514';
                        END IF;
                        action := 'developer_project.provisioned';
                    ELSE
                        IF OLD.stage = 'TurnedOver' OR NEW.stage = 'TurnedOver' OR NEW.revision <> OLD.revision + 1 THEN
                            RAISE EXCEPTION 'Invalid project update' USING ERRCODE = '23514';
                        END IF;
                        action := 'developer_project.updated';
                        previous := jsonb_build_object('stage', OLD.stage, 'plannedUnits', OLD.planned_units,
                            'phases', OLD.phases, 'targetTurnover', OLD.target_turnover, 'revision', OLD.revision);
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, action, 'developer_project', NEW.tenant_id::text, previous,
                        jsonb_build_object('stage', NEW.stage, 'plannedUnits', NEW.planned_units,
                            'phases', NEW.phases, 'targetTurnover', NEW.target_turnover, 'revision', NEW.revision));
                    RETURN NEW;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_developer_project() FROM PUBLIC;
                CREATE TRIGGER audit_developer_projects AFTER INSERT OR UPDATE ON komunidad.developer_projects
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_developer_project();

                CREATE FUNCTION komunidad.provision_developer_project(source_id uuid, project_id uuid, project_name text,
                    template text, project_town text, units integer, phase_count integer, turnover date) RETURNS void
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    account uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                    current_tenant uuid := nullif(current_setting('app.tenant_id', true), '')::uuid;
                    now_at timestamptz;
                    term_end timestamptz;
                BEGIN
                    IF account IS NULL OR source_id IS NULL OR source_id IS DISTINCT FROM current_tenant
                        OR project_id IS NULL OR project_id = source_id THEN
                        RAISE EXCEPTION 'An authorized source association is required' USING ERRCODE = '42501';
                    END IF;
                    -- Share the operator bootstrap lock for this association ID.
                    PERFORM pg_advisory_xact_lock(hashtextextended('b' || project_id::text, 0));
                    PERFORM 1 FROM komunidad.associations a WHERE a.tenant_id = source_id FOR UPDATE;
                    now_at := clock_timestamp();
                    SELECT m.ends_at INTO term_end FROM komunidad.memberships m
                        WHERE m.tenant_id = source_id AND m.user_id = account AND m.role = 'DeveloperRepresentative'
                            AND NOT m.is_revoked AND m.starts_at <= now_at AND m.ends_at > now_at;
                    IF term_end IS NULL OR EXISTS (SELECT 1 FROM komunidad.developer_projects p WHERE p.tenant_id = source_id) THEN
                        RAISE EXCEPTION 'An active developer appointment in a source association is required' USING ERRCODE = '42501';
                    END IF;

                    PERFORM set_config('app.tenant_id', project_id::text, true);
                    IF EXISTS (SELECT 1 FROM komunidad.associations a WHERE a.tenant_id = project_id) THEN
                        IF EXISTS (SELECT 1 FROM komunidad.developer_projects p JOIN komunidad.associations a USING (tenant_id)
                            WHERE p.tenant_id = project_id AND p.source_association_id = source_id AND p.provisioned_by = account
                                AND p.revision = 0 AND a.name = project_name AND a.association_type = template
                                AND p.town = project_town AND p.planned_units = units AND p.phases = phase_count
                                AND p.target_turnover = turnover) THEN
                            PERFORM set_config('app.tenant_id', source_id::text, true);
                            RETURN;
                        END IF;
                        RAISE EXCEPTION 'Project identifier is already in use' USING ERRCODE = '23505';
                    END IF;

                    INSERT INTO komunidad.associations (tenant_id, name, association_type) VALUES (project_id, project_name, template);
                    INSERT INTO komunidad.memberships (tenant_id, user_id, role, starts_at, ends_at, is_revoked)
                        VALUES (project_id, account, 'DeveloperRepresentative', now_at, term_end, false);
                    PERFORM set_config('app.developer_provisioning', 'on', true);
                    INSERT INTO komunidad.developer_projects (tenant_id, source_association_id, provisioned_by, town,
                        planned_units, phases, target_turnover, stage, revision)
                        VALUES (project_id, source_id, account, project_town, units, phase_count, turnover, 'Selling', 0);
                    PERFORM set_config('app.developer_provisioning', '', true);
                    PERFORM set_config('app.tenant_id', source_id::text, true);
                    PERFORM komunidad.append_audit(source_id, 'developer_project.created_from_source', 'developer_project',
                        project_id::text, NULL, jsonb_build_object('associationType', template));
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.provision_developer_project(uuid, uuid, text, text, text, integer, integer, date) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.provision_developer_project(uuid, uuid, text, text, text, integer, integer, date) TO komunidad_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain the provisioned associations and project history with a forward migration.");
    }
}
