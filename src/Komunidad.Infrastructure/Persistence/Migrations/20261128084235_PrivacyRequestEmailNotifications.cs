using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PrivacyRequestEmailNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "notify_by_email",
                schema: "komunidad",
                table: "privacy_requests",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "privacy_request_email_attempts",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    submitted = table.Column<bool>(type: "boolean", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_privacy_request_email_attempts", x => new { x.tenant_id, x.request_id });
                    table.ForeignKey(
                        name: "FK_privacy_request_email_attempts_privacy_requests_tenant_id_r~",
                        columns: x => new { x.tenant_id, x.request_id },
                        principalSchema: "komunidad",
                        principalTable: "privacy_requests",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });
            migrationBuilder.Sql("""
                ALTER TABLE komunidad.privacy_request_email_attempts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.privacy_request_email_attempts FORCE ROW LEVEL SECURITY;
                CREATE POLICY privacy_email_reviewers ON komunidad.privacy_request_email_attempts
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid AND EXISTS (
                        SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = privacy_request_email_attempts.tenant_id
                            AND m.user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                            AND m.role = 'AssociationAdmin' AND NOT m.is_revoked AND m.starts_at <= statement_timestamp()
                            AND (m.ends_at IS NULL OR m.ends_at > statement_timestamp())
                    ));
                GRANT SELECT, INSERT ON komunidad.privacy_request_email_attempts TO komunidad_app;
                GRANT UPDATE (submitted) ON komunidad.privacy_request_email_attempts TO komunidad_app;
                ALTER TABLE komunidad.privacy_request_email_attempts ADD CONSTRAINT fk_privacy_email_officer
                    FOREIGN KEY (requested_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_privacy_email_attempts BEFORE DELETE OR TRUNCATE ON komunidad.privacy_request_email_attempts
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_privacy_email_attempt() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                BEGIN
                    IF actor_id IS NULL OR NEW.requested_by IS DISTINCT FROM actor_id OR NOT EXISTS (
                        SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = NEW.tenant_id AND m.user_id = actor_id
                            AND m.role = 'AssociationAdmin' AND NOT m.is_revoked AND m.starts_at <= NEW.requested_at
                            AND (m.ends_at IS NULL OR m.ends_at > NEW.requested_at)
                    ) THEN RAISE EXCEPTION 'Privacy notifications require an active administrator' USING ERRCODE = '42501'; END IF;
                    IF TG_OP = 'INSERT' AND (NEW.submitted IS NOT NULL OR NOT EXISTS (
                        SELECT 1 FROM komunidad.privacy_requests r
                        JOIN komunidad.billing_contacts c ON c.tenant_id = r.tenant_id AND c.user_id = r.requested_by
                        JOIN komunidad.memberships m ON m.tenant_id = r.tenant_id AND m.user_id = r.requested_by
                        WHERE r.tenant_id = NEW.tenant_id AND r.id = NEW.request_id AND r.requested_by <> actor_id
                            AND r.notify_by_email AND r.closed_at <= NEW.requested_at AND c.verified_email IS NOT NULL
                            AND m.role IN ('Owner', 'Resident') AND NOT m.is_revoked AND m.starts_at <= NEW.requested_at
                            AND (m.ends_at IS NULL OR m.ends_at > NEW.requested_at)
                    )) THEN RAISE EXCEPTION 'Privacy notifications require an opted-in closed request and a verified eligible recipient' USING ERRCODE = '23514'; END IF;
                    IF TG_OP = 'UPDATE' AND (OLD.submitted IS NOT NULL OR NEW.submitted IS NULL OR
                        (to_jsonb(OLD) - 'submitted') IS DISTINCT FROM (to_jsonb(NEW) - 'submitted')) THEN
                        RAISE EXCEPTION 'Privacy notification outcomes can be recorded once' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id,
                        CASE WHEN TG_OP = 'INSERT' THEN 'privacy_request.email_requested' ELSE 'privacy_request.email_completed' END,
                        'privacy_request', NEW.request_id::text, NULL, jsonb_build_object('mailSubmitted', NEW.submitted));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_privacy_email_attempt() FROM PUBLIC;
                CREATE TRIGGER audit_privacy_email_attempt AFTER INSERT OR UPDATE ON komunidad.privacy_request_email_attempts
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_privacy_email_attempt();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain privacy notification attempts with a forward migration.");
    }
}
