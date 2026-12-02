using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScheduledMonthlyBilling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_setting_version_catalog",
                schema: "komunidad",
                table: "setting_versions");

            migrationBuilder.AlterColumn<Guid>(
                name: "posted_by",
                schema: "komunidad",
                table: "billing_runs",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddCheckConstraint(
                name: "ck_setting_version_catalog",
                schema: "komunidad",
                table: "setting_versions",
                sql: "(key = 'association.unit_label' AND layer = 2 AND value IN ('\"Lot\"'::jsonb, '\"Unit\"'::jsonb)) OR\n(key = 'billing.grace_days' AND layer = 2 AND value::text ~ '^[0-9]+$' AND value <= '60'::jsonb) OR\n(key = 'billing.scheduled_day' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '28'::jsonb) OR\n(key = 'payments.association_absorbs_fee' AND layer = 2 AND jsonb_typeof(value) = 'boolean') OR\n(key = 'payments.convenience_fee_enabled' AND layer = 3 AND jsonb_typeof(value) = 'boolean') OR\n(layer = 3 AND jsonb_typeof(value) = 'boolean' AND key IN (\n    'role_permissions.board_member.audit.read', 'role_permissions.treasurer.audit.read',\n    'role_permissions.owner.unit.read', 'role_permissions.resident.unit.read',\n    'role_permissions.authorized_representative.unit.read'))");
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION komunidad.capture_billing_run_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    day_of_month integer;
                    effective_at timestamptz;
                    local_posted_on date := (NEW.posted_at AT TIME ZONE 'Asia/Manila')::date;
                BEGIN
                    IF NEW.posted_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid THEN
                        RAISE EXCEPTION 'Billing run actor does not match the session' USING ERRCODE = '42501';
                    END IF;
                    IF NEW.posted_by IS NULL THEN
                        SELECT v.value::integer, greatest(v.requested_effective_at, d.decided_at)
                        INTO day_of_month, effective_at
                        FROM komunidad.setting_versions AS v
                        JOIN komunidad.setting_decisions AS d ON d.tenant_id = v.tenant_id AND d.version_id = v.id
                        WHERE v.tenant_id = NEW.tenant_id AND v.key = 'billing.scheduled_day' AND d.approved
                            AND greatest(v.requested_effective_at, d.decided_at) <= NEW.posted_at
                        ORDER BY greatest(v.requested_effective_at, d.decided_at) DESC, v.sequence DESC
                        LIMIT 1;
                        IF day_of_month IS DISTINCT FROM extract(day FROM NEW.due_on)::integer
                            OR effective_at > (NEW.due_on::timestamp AT TIME ZONE 'Asia/Manila')
                            OR NEW.due_on > local_posted_on
                            OR NEW.period <> date_trunc('month', local_posted_on::timestamp)::date THEN
                            RAISE EXCEPTION 'Scheduled billing requires an active and due schedule' USING ERRCODE = '23514';
                        END IF;
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'billing_run.posted', 'billing_run', NEW.id::text, NULL,
                        jsonb_build_object('period', NEW.period, 'dueOn', NEW.due_on, 'snapshotId', NEW.settings_snapshot_id,
                            'reviewSha256', NEW.review_hash, 'units', NEW.unit_count, 'entries', NEW.entry_count,
                            'totalCentavos', NEW.total_centavos, 'source', CASE WHEN NEW.posted_by IS NULL THEN 'scheduled' ELSE 'manual' END));
                    RETURN NULL;
                END; $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain scheduled billing settings and posted dues with a forward migration.");
    }
}
