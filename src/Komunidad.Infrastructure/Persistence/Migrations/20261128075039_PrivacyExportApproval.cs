using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PrivacyExportApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "export_approved",
                schema: "komunidad",
                table: "privacy_requests",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "ck_privacy_request_export_approval",
                schema: "komunidad",
                table: "privacy_requests",
                sql: "NOT export_approved OR (kind = 'Export' AND closed_at IS NOT NULL AND outcome = 'Resolved')");
            migrationBuilder.Sql("""
                GRANT UPDATE (export_approved) ON komunidad.privacy_requests TO komunidad_app;

                CREATE OR REPLACE FUNCTION komunidad.capture_privacy_request() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                    event_actor uuid;
                    event_at timestamptz;
                    event_action text;
                    permitted_roles text[];
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        IF NEW.closed_at IS NOT NULL THEN
                            RAISE EXCEPTION 'Privacy requests start open' USING ERRCODE = '23514';
                        END IF;
                        event_actor := NEW.requested_by;
                        event_at := NEW.requested_at;
                        permitted_roles := ARRAY['Owner', 'Resident'];
                        event_action := 'privacy_request.submitted';
                    ELSE
                        IF OLD.closed_at IS NOT NULL OR NEW.closed_at IS NULL OR NEW.closed_by = NEW.requested_by OR
                            (to_jsonb(OLD) - ARRAY['closed_by', 'closed_at', 'outcome', 'protected_response', 'export_approved']) IS DISTINCT FROM
                            (to_jsonb(NEW) - ARRAY['closed_by', 'closed_at', 'outcome', 'protected_response', 'export_approved']) THEN
                            RAISE EXCEPTION 'Invalid privacy request closure' USING ERRCODE = '23514';
                        END IF;
                        event_actor := NEW.closed_by;
                        event_at := NEW.closed_at;
                        permitted_roles := ARRAY['AssociationAdmin'];
                        event_action := 'privacy_request.closed';
                    END IF;
                    IF actor_id IS NULL OR event_actor IS DISTINCT FROM actor_id OR NOT EXISTS (
                        SELECT 1 FROM komunidad.memberships WHERE tenant_id = NEW.tenant_id AND user_id = actor_id
                            AND role = ANY(permitted_roles) AND NOT is_revoked AND starts_at <= event_at
                            AND (ends_at IS NULL OR ends_at > event_at)
                    ) THEN RAISE EXCEPTION 'Privacy request action requires its active participant' USING ERRCODE = '42501'; END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, event_action, 'privacy_request', NEW.id::text, NULL,
                        jsonb_build_object('kind', NEW.kind, 'outcome', NEW.outcome, 'eventAt', event_at,
                            'exportApproved', NEW.export_approved));
                    RETURN NEW;
                END; $$;

                CREATE FUNCTION komunidad.record_privacy_export(request_id uuid, recorded_at timestamptz)
                RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    tenant uuid := nullif(current_setting('app.tenant_id', true), '')::uuid;
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM komunidad.privacy_requests AS request
                        JOIN komunidad.memberships AS member ON member.tenant_id = request.tenant_id AND member.user_id = request.requested_by
                        WHERE request.tenant_id = tenant AND request.id = request_id AND request.requested_by = actor_id
                            AND request.kind = 'Export' AND request.outcome = 'Resolved' AND request.export_approved
                            AND recorded_at >= request.closed_at AND recorded_at < request.closed_at + interval '168 hours'
                            AND statement_timestamp() < request.closed_at + interval '168 hours'
                            AND member.role IN ('Owner', 'Resident') AND NOT member.is_revoked
                            AND member.starts_at <= recorded_at AND member.starts_at <= statement_timestamp()
                            AND (member.ends_at IS NULL OR (member.ends_at > recorded_at AND member.ends_at > statement_timestamp()))
                    ) THEN RAISE EXCEPTION 'Privacy export requires the active requester and current approval' USING ERRCODE = '42501'; END IF;
                    PERFORM komunidad.append_audit(tenant, 'privacy_request.export_generated', 'privacy_request', request_id::text,
                        NULL, jsonb_build_object('format', 'json', 'recordedAt', recorded_at));
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.record_privacy_export(uuid, timestamptz) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.record_privacy_export(uuid, timestamptz) TO komunidad_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain privacy export approvals and audit history with a forward migration.");
    }
}
