using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ComplianceReminderEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_compliance_deadline_details",
                schema: "komunidad",
                table: "compliance_deadlines");

            migrationBuilder.AddColumn<string>(
                name: "reminder_role",
                schema: "komunidad",
                table: "compliance_deadlines",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "compliance_reminder_attempts",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deadline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    due_on = table.Column<DateOnly>(type: "date", nullable: false),
                    recipient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    claimed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    submitted = table.Column<bool>(type: "boolean", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_compliance_reminder_attempts", x => new { x.tenant_id, x.deadline_id, x.due_on, x.recipient_id });
                    table.ForeignKey(
                        name: "FK_compliance_reminder_attempts_compliance_deadlines_tenant_id~",
                        columns: x => new { x.tenant_id, x.deadline_id },
                        principalSchema: "komunidad",
                        principalTable: "compliance_deadlines",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_compliance_deadline_details",
                schema: "komunidad",
                table: "compliance_deadlines",
                sql: "length(btrim(title)) > 0 AND length(btrim(responsible)) > 0\nAND source IN ('Regulatory', 'Bylaws', 'Contract', 'Vendor', 'Internal')\nAND due_on BETWEEN '1900-01-01' AND '2100-12-31' AND reminder_days BETWEEN 0 AND 90\nAND revision >= 1 AND (completed_at IS NULL OR completed_at <= updated_at)\nAND (reminder_role IS NULL OR reminder_role IN ('AssociationAdmin', 'BoardMember', 'PropertyManager', 'Treasurer'))");

            migrationBuilder.Sql("""
                GRANT UPDATE (reminder_role) ON komunidad.compliance_deadlines TO komunidad_app;
                ALTER TABLE komunidad.compliance_reminder_attempts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.compliance_reminder_attempts FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.compliance_reminder_attempts
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.compliance_reminder_attempts TO komunidad_app;
                GRANT UPDATE (submitted) ON komunidad.compliance_reminder_attempts TO komunidad_app;
                CREATE TRIGGER preserve_compliance_reminder_attempts BEFORE DELETE OR TRUNCATE ON komunidad.compliance_reminder_attempts
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_compliance_reminder_audience() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        IF NEW.reminder_role IS NOT DISTINCT FROM OLD.reminder_role THEN RETURN NEW; END IF;
                    ELSIF NEW.reminder_role IS NULL THEN RETURN NEW;
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'compliance_reminder.audience_changed', 'compliance_reminder',
                        NEW.id::text, NULL, jsonb_build_object('role', NEW.reminder_role, 'revision', NEW.revision));
                    RETURN NEW;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_compliance_reminder_audience() FROM PUBLIC;
                CREATE TRIGGER audit_compliance_reminder_audience AFTER INSERT OR UPDATE ON komunidad.compliance_deadlines
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_compliance_reminder_audience();

                CREATE FUNCTION komunidad.capture_compliance_reminder_attempt() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    event_action text;
                    local_day date := (NEW.claimed_at AT TIME ZONE 'Asia/Manila')::date;
                BEGIN
                    IF nullif(current_setting('app.actor_id', true), '') IS NOT NULL THEN
                        RAISE EXCEPTION 'Compliance reminder attempts are system actions' USING ERRCODE = '42501';
                    END IF;
                    IF TG_OP = 'INSERT' THEN
                        IF NEW.submitted IS NOT NULL OR NOT EXISTS (
                            SELECT 1 FROM komunidad.compliance_deadlines d
                            JOIN komunidad.memberships m ON m.tenant_id = d.tenant_id AND m.role = d.reminder_role
                            JOIN komunidad.billing_contacts c ON c.tenant_id = m.tenant_id AND c.user_id = m.user_id
                            WHERE d.tenant_id = NEW.tenant_id AND d.id = NEW.deadline_id AND d.completed_at IS NULL
                                AND d.due_on = NEW.due_on AND local_day BETWEEN d.due_on - d.reminder_days AND d.due_on
                                AND m.user_id = NEW.recipient_id AND NOT m.is_revoked AND m.starts_at <= NEW.claimed_at
                                AND (m.ends_at IS NULL OR m.ends_at > NEW.claimed_at) AND c.verified_email IS NOT NULL
                        ) THEN RAISE EXCEPTION 'Compliance reminder recipient is ineligible' USING ERRCODE = '23514'; END IF;
                        event_action := 'compliance_reminder.claimed';
                    ELSE
                        IF OLD.submitted IS NOT NULL OR NEW.submitted IS NULL OR
                            (to_jsonb(OLD) - 'submitted') IS DISTINCT FROM (to_jsonb(NEW) - 'submitted') THEN
                            RAISE EXCEPTION 'Compliance reminder outcomes are immutable' USING ERRCODE = '23514';
                        END IF;
                        event_action := 'compliance_reminder.outcome_recorded';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, event_action, 'compliance_reminder_attempt',
                        NEW.deadline_id::text, NULL, jsonb_build_object('dueOn', NEW.due_on, 'submitted', NEW.submitted));
                    RETURN NEW;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_compliance_reminder_attempt() FROM PUBLIC;
                CREATE TRIGGER audit_compliance_reminder_attempt AFTER INSERT OR UPDATE ON komunidad.compliance_reminder_attempts
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_compliance_reminder_attempt();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER audit_compliance_reminder_audience ON komunidad.compliance_deadlines;
                DROP FUNCTION komunidad.capture_compliance_reminder_audience();
                """);
            migrationBuilder.DropTable(
                name: "compliance_reminder_attempts",
                schema: "komunidad");
            migrationBuilder.Sql("DROP FUNCTION komunidad.capture_compliance_reminder_attempt()");

            migrationBuilder.DropCheckConstraint(
                name: "ck_compliance_deadline_details",
                schema: "komunidad",
                table: "compliance_deadlines");

            migrationBuilder.DropColumn(
                name: "reminder_role",
                schema: "komunidad",
                table: "compliance_deadlines");

            migrationBuilder.AddCheckConstraint(
                name: "ck_compliance_deadline_details",
                schema: "komunidad",
                table: "compliance_deadlines",
                sql: "length(btrim(title)) > 0 AND length(btrim(responsible)) > 0\nAND source IN ('Regulatory', 'Bylaws', 'Contract', 'Vendor', 'Internal')\nAND due_on BETWEEN '1900-01-01' AND '2100-12-31' AND reminder_days BETWEEN 0 AND 90\nAND revision >= 1 AND (completed_at IS NULL OR completed_at <= updated_at)");
        }
    }
}
