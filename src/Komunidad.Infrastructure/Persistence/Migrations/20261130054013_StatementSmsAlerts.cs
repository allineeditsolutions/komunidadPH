using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StatementSmsAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "statement_sms_enabled",
                schema: "komunidad",
                table: "resident_mobile_contacts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "statement_sms_attempts",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recipient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_statement_sms_attempts", x => new { x.tenant_id, x.run_id, x.recipient_id });
                    table.CheckConstraint("ck_statement_sms_outcome", "outcome IS NULL OR outcome IN ('Submitted', 'Unconfirmed', 'Skipped')");
                    table.ForeignKey(
                        name: "FK_statement_sms_attempts_billing_runs_tenant_id_run_id",
                        columns: x => new { x.tenant_id, x.run_id },
                        principalSchema: "komunidad",
                        principalTable: "billing_runs",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_resident_mobile_sms_verified",
                schema: "komunidad",
                table: "resident_mobile_contacts",
                sql: "NOT statement_sms_enabled OR verified_number IS NOT NULL");
            migrationBuilder.Sql("""
                GRANT UPDATE (statement_sms_enabled) ON komunidad.resident_mobile_contacts TO komunidad_app;
                CREATE POLICY statement_sms_contact_lookup ON komunidad.resident_mobile_contacts FOR SELECT TO komunidad_migrator
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND statement_sms_enabled AND verified_number IS NOT NULL);

                CREATE FUNCTION komunidad.statement_sms_targets(p_run uuid, p_at timestamptz)
                RETURNS TABLE (recipient_id uuid, verified_number text)
                LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                    SELECT contact.user_id, contact.verified_number
                    FROM komunidad.resident_mobile_contacts AS contact
                    WHERE contact.tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND contact.statement_sms_enabled AND contact.verified_number IS NOT NULL
                        AND EXISTS (SELECT 1 FROM komunidad.memberships AS requester
                            WHERE requester.tenant_id = contact.tenant_id
                                AND requester.user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                                AND requester.role = 'Treasurer' AND NOT requester.is_revoked
                                AND requester.starts_at <= p_at AND requester.starts_at <= statement_timestamp()
                                AND (requester.ends_at IS NULL OR (requester.ends_at > p_at AND requester.ends_at > statement_timestamp())))
                        AND EXISTS (SELECT 1 FROM komunidad.statement_deliveries AS delivery
                            JOIN komunidad.unit_grants AS grant_row ON grant_row.tenant_id = delivery.tenant_id AND grant_row.id = delivery.grant_id
                            JOIN komunidad.memberships AS recipient ON recipient.tenant_id = grant_row.tenant_id
                                AND recipient.user_id = grant_row.user_id AND recipient.role = grant_row.role
                            WHERE delivery.tenant_id = contact.tenant_id AND delivery.run_id = p_run
                                AND delivery.recipient_id = contact.user_id AND grant_row.user_id = contact.user_id
                                AND delivery.delivered_at <= p_at
                                AND grant_row.revoked_at IS NULL AND grant_row.starts_at <= p_at
                                AND (grant_row.ends_at IS NULL OR grant_row.ends_at > p_at)
                                AND NOT recipient.is_revoked AND recipient.starts_at <= p_at
                                AND (recipient.ends_at IS NULL OR recipient.ends_at > p_at));
                $$;
                REVOKE ALL ON FUNCTION komunidad.statement_sms_targets(uuid, timestamptz) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.statement_sms_targets(uuid, timestamptz) TO komunidad_app;

                CREATE FUNCTION komunidad.capture_statement_sms_preference() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'statement_sms.preference_changed', 'resident_mobile_contact',
                        NEW.user_id::text, jsonb_build_object('enabled', OLD.statement_sms_enabled),
                        jsonb_build_object('enabled', NEW.statement_sms_enabled));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_statement_sms_preference() FROM PUBLIC;
                CREATE TRIGGER audit_statement_sms_preference AFTER UPDATE OF statement_sms_enabled ON komunidad.resident_mobile_contacts
                    FOR EACH ROW WHEN (OLD.statement_sms_enabled IS DISTINCT FROM NEW.statement_sms_enabled)
                    EXECUTE FUNCTION komunidad.capture_statement_sms_preference();

                ALTER TABLE komunidad.statement_sms_attempts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.statement_sms_attempts FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.statement_sms_attempts
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.statement_sms_attempts TO komunidad_app;
                GRANT UPDATE (outcome) ON komunidad.statement_sms_attempts TO komunidad_app;
                CREATE TRIGGER preserve_statement_sms BEFORE DELETE OR TRUNCATE ON komunidad.statement_sms_attempts
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_statement_sms_attempt() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NEW.requested_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid THEN
                        RAISE EXCEPTION 'Statement SMS outcomes require their requesting actor' USING ERRCODE = '42501';
                    END IF;
                    IF TG_OP = 'INSERT' AND (NEW.outcome IS NOT NULL OR NOT EXISTS (
                        SELECT 1 FROM komunidad.statement_sms_targets(NEW.run_id, NEW.requested_at) AS target
                            WHERE target.recipient_id = NEW.recipient_id
                    )) THEN
                        RAISE EXCEPTION 'Statement SMS requires a delivered statement and an opted-in verified number' USING ERRCODE = '23514';
                    END IF;
                    IF TG_OP = 'UPDATE' AND (OLD.outcome IS NOT NULL OR NEW.outcome IS NULL) THEN
                        RAISE EXCEPTION 'Statement SMS outcome can be recorded once' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id,
                        CASE WHEN TG_OP = 'INSERT' THEN 'statement_sms.requested' ELSE 'statement_sms.completed' END,
                        'billing_run', NEW.run_id::text, NULL, jsonb_build_object('recipientId', NEW.recipient_id, 'outcome', NEW.outcome));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_statement_sms_attempt() FROM PUBLIC;
                CREATE TRIGGER audit_statement_sms_attempt AFTER INSERT OR UPDATE ON komunidad.statement_sms_attempts
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_statement_sms_attempt();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain statement SMS audit history with a forward migration.");
    }
}
