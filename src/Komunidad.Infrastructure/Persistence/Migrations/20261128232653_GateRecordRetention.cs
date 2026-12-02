using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GateRecordRetention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_setting_version_catalog",
                schema: "komunidad",
                table: "setting_versions");

            migrationBuilder.CreateIndex(
                name: "IX_visitor_passes_tenant_id_ends_at",
                schema: "komunidad",
                table: "visitor_passes",
                columns: new[] { "tenant_id", "ends_at" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_setting_version_catalog",
                schema: "komunidad",
                table: "setting_versions",
                sql: "(key = 'association.unit_label' AND layer = 2 AND value IN ('\"Lot\"'::jsonb, '\"Unit\"'::jsonb)) OR\n(key = 'transparency.tenants_enabled' AND layer = 2 AND jsonb_typeof(value) = 'boolean') OR\n(key = 'gate.retention_days' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '3650'::jsonb) OR\n(key = 'billing.grace_days' AND layer = 2 AND value::text ~ '^[0-9]+$' AND value <= '60'::jsonb) OR\n(key = 'expenses.treasurer_limit_pesos' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '100000000'::jsonb) OR\n(key = 'billing.monthly_penalty_percent' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '100'::jsonb) OR\n(key = 'billing.scheduled_day' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '28'::jsonb) OR\n(key = 'payments.association_absorbs_fee' AND layer = 2 AND jsonb_typeof(value) = 'boolean') OR\n(key = 'payments.convenience_fee_enabled' AND layer = 3 AND jsonb_typeof(value) = 'boolean') OR\n(layer = 3 AND jsonb_typeof(value) = 'boolean' AND key IN (\n    'role_permissions.board_member.audit.read', 'role_permissions.treasurer.audit.read',\n    'role_permissions.owner.unit.read', 'role_permissions.resident.unit.read',\n    'role_permissions.authorized_representative.unit.read'))");
            foreach (var table in new[] { "visitor_passes", "gate_entries", "gate_exits" })
            {
                migrationBuilder.Sql($"""
                    CREATE POLICY gate_retention_read ON komunidad.{table} FOR SELECT TO komunidad_migrator
                        USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                    CREATE POLICY gate_retention_delete ON komunidad.{table} FOR DELETE TO komunidad_migrator
                        USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                    """);
            }

            migrationBuilder.Sql("""
                CREATE FUNCTION komunidad.guard_gate_history() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF TG_OP = 'DELETE' AND current_user = 'komunidad_migrator'
                        AND current_setting('app.gate_retention', true) = 'enabled' THEN
                        RETURN NULL;
                    END IF;
                    RAISE EXCEPTION 'Visitor history is append only' USING ERRCODE = '42501';
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.guard_gate_history() FROM PUBLIC;

                CREATE OR REPLACE TRIGGER preserve_visitor_passes BEFORE DELETE OR TRUNCATE ON komunidad.visitor_passes
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.guard_gate_history();
                CREATE OR REPLACE TRIGGER preserve_gate_entries BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.gate_entries
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.guard_gate_history();
                CREATE OR REPLACE TRIGGER preserve_gate_exits BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.gate_exits
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.guard_gate_history();

                CREATE FUNCTION komunidad.gate_retention_cutoff(days integer, reference_time timestamptz) RETURNS timestamptz
                LANGUAGE sql STABLE SET search_path = pg_catalog, pg_temp AS $$
                    SELECT ((reference_time AT TIME ZONE 'Asia/Manila')::date - days)::timestamp
                        AT TIME ZONE 'Asia/Manila';
                $$;
                REVOKE ALL ON FUNCTION komunidad.gate_retention_cutoff(integer, timestamptz) FROM PUBLIC;

                CREATE FUNCTION komunidad.gate_retention_candidates(tenant uuid, cutoff timestamptz)
                RETURNS TABLE (id uuid, ends_at timestamptz, has_entry boolean, has_exit boolean, eligible boolean)
                LANGUAGE sql STABLE AS $$
                    SELECT p.id, p.ends_at, e.pass_id IS NOT NULL, x.pass_id IS NOT NULL,
                        e.pass_id IS NULL OR coalesce(x.exited_at <= cutoff, false)
                    FROM komunidad.visitor_passes p
                    LEFT JOIN komunidad.gate_entries e ON e.tenant_id = p.tenant_id AND e.pass_id = p.id
                    LEFT JOIN komunidad.gate_exits x ON x.tenant_id = p.tenant_id AND x.pass_id = p.id
                    WHERE p.tenant_id = tenant AND p.ends_at <= cutoff;
                $$;
                REVOKE ALL ON FUNCTION komunidad.gate_retention_candidates(uuid, timestamptz) FROM PUBLIC;

                CREATE FUNCTION komunidad.preview_gate_retention(days integer)
                RETURNS TABLE ("Cutoff" timestamptz, "Passes" bigint, "Entries" bigint, "Exits" bigint, "OpenVisits" bigint)
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    tenant uuid := nullif(current_setting('app.tenant_id', true), '')::uuid;
                    actor uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                    cutoff timestamptz;
                BEGIN
                    IF days IS NULL OR days NOT BETWEEN 1 AND 3650 THEN
                        RAISE EXCEPTION 'Gate retention days must be between 1 and 3650' USING ERRCODE = '22023';
                    END IF;
                    IF NOT EXISTS (
                        SELECT 1 FROM komunidad.memberships m
                        WHERE m.tenant_id = tenant AND m.user_id = actor AND NOT m.is_revoked
                            AND m.role IN ('AssociationAdmin', 'PropertyManager', 'DeveloperRepresentative', 'BoardMember')
                            AND m.starts_at <= statement_timestamp()
                            AND (m.ends_at IS NULL OR m.ends_at > statement_timestamp())
                    ) THEN RAISE EXCEPTION 'Settings permission required' USING ERRCODE = '42501'; END IF;
                    cutoff := komunidad.gate_retention_cutoff(days, statement_timestamp());
                    RETURN QUERY SELECT cutoff,
                        count(*) FILTER (WHERE c.eligible),
                        count(*) FILTER (WHERE c.eligible AND c.has_entry),
                        count(*) FILTER (WHERE c.eligible AND c.has_exit),
                        count(*) FILTER (WHERE c.has_entry AND NOT c.has_exit)
                    FROM komunidad.gate_retention_candidates(tenant, cutoff) c;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.preview_gate_retention(integer) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.preview_gate_retention(integer) TO komunidad_app;

                CREATE FUNCTION komunidad.run_gate_retention() RETURNS integer
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    tenant uuid := nullif(current_setting('app.tenant_id', true), '')::uuid;
                    policy_id uuid;
                    days integer;
                    checked_at timestamptz;
                    cutoff timestamptz;
                    candidates uuid[];
                    passes_removed integer;
                    entries_removed integer;
                    exits_removed integer;
                BEGIN
                    IF tenant IS NULL OR nullif(current_setting('app.actor_id', true), '') IS NOT NULL THEN
                        RAISE EXCEPTION 'Gate retention requires a worker tenant scope' USING ERRCODE = '42501';
                    END IF;
                    PERFORM 1 FROM komunidad.associations a WHERE a.tenant_id = tenant FOR UPDATE;
                    IF NOT FOUND THEN RETURN 0; END IF;

                    checked_at := clock_timestamp();
                    SELECT v.id, v.value::integer INTO policy_id, days
                    FROM komunidad.setting_versions v
                    JOIN komunidad.setting_decisions d ON d.tenant_id = v.tenant_id AND d.version_id = v.id
                    WHERE v.tenant_id = tenant AND v.key = 'gate.retention_days' AND v.layer = 3 AND d.approved
                        AND greatest(v.requested_effective_at, d.decided_at) <= checked_at
                    ORDER BY greatest(v.requested_effective_at, d.decided_at) DESC, v.sequence DESC
                    LIMIT 1;
                    IF days IS NULL OR days = 0 THEN RETURN 0; END IF;

                    cutoff := komunidad.gate_retention_cutoff(days, checked_at);
                    SELECT array_agg(c.id) INTO candidates
                    FROM (
                        SELECT r.id FROM komunidad.gate_retention_candidates(tenant, cutoff) r
                        WHERE r.eligible ORDER BY r.ends_at, r.id LIMIT 500
                    ) c;
                    IF candidates IS NULL THEN RETURN 0; END IF;

                    PERFORM set_config('app.gate_retention', 'enabled', true);
                    DELETE FROM komunidad.gate_exits x WHERE x.tenant_id = tenant AND x.pass_id = ANY(candidates);
                    GET DIAGNOSTICS exits_removed = ROW_COUNT;
                    DELETE FROM komunidad.gate_entries e WHERE e.tenant_id = tenant AND e.pass_id = ANY(candidates);
                    GET DIAGNOSTICS entries_removed = ROW_COUNT;
                    DELETE FROM komunidad.visitor_passes p WHERE p.tenant_id = tenant AND p.id = ANY(candidates);
                    GET DIAGNOSTICS passes_removed = ROW_COUNT;
                    PERFORM set_config('app.gate_retention', '', true);

                    PERFORM komunidad.append_audit(tenant, 'gate_retention.applied', 'gate_retention', policy_id::text, NULL,
                        jsonb_build_object('policyDays', days, 'cutoff', cutoff, 'passesRemoved', passes_removed,
                            'entriesRemoved', entries_removed, 'exitsRemoved', exits_removed));
                    RETURN passes_removed;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.run_gate_retention() FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.run_gate_retention() TO komunidad_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Change retention policy with a forward migration.");
    }
}
