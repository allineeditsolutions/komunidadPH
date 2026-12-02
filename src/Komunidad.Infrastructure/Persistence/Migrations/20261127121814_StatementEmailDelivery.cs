using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StatementEmailDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "statement_email_attempts",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recipient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    submitted = table.Column<bool>(type: "boolean", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_statement_email_attempts", x => new { x.tenant_id, x.run_id, x.recipient_id });
                    table.ForeignKey(
                        name: "FK_statement_email_attempts_billing_runs_tenant_id_run_id",
                        columns: x => new { x.tenant_id, x.run_id },
                        principalSchema: "komunidad",
                        principalTable: "billing_runs",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });
            migrationBuilder.Sql("""
                ALTER TABLE komunidad.statement_email_attempts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.statement_email_attempts FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.statement_email_attempts
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.statement_email_attempts TO komunidad_app;
                GRANT UPDATE (submitted) ON komunidad.statement_email_attempts TO komunidad_app;
                ALTER TABLE komunidad.statement_email_attempts ADD CONSTRAINT fk_statement_email_requester
                    FOREIGN KEY (requested_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.statement_email_attempts ADD CONSTRAINT fk_statement_email_recipient
                    FOREIGN KEY (recipient_id) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_statement_email BEFORE DELETE OR TRUNCATE ON komunidad.statement_email_attempts
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_statement_email_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NEW.requested_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid
                        OR (TG_OP = 'INSERT' AND NOT EXISTS (
                            SELECT 1 FROM komunidad.memberships AS member
                            WHERE member.tenant_id = NEW.tenant_id AND member.user_id = NEW.requested_by
                                AND member.role = 'Treasurer' AND NOT member.is_revoked
                                AND member.starts_at <= NEW.requested_at AND (member.ends_at IS NULL OR member.ends_at > NEW.requested_at)
                        )) THEN
                        RAISE EXCEPTION 'Statement email requires the treasurer' USING ERRCODE = '42501';
                    END IF;
                    IF TG_OP = 'INSERT' AND (NEW.submitted IS NOT NULL OR NOT EXISTS (
                        SELECT 1 FROM komunidad.statement_deliveries AS delivery
                        JOIN komunidad.billing_contacts AS contact
                            ON contact.tenant_id = delivery.tenant_id AND contact.user_id = delivery.recipient_id
                        WHERE delivery.tenant_id = NEW.tenant_id AND delivery.run_id = NEW.run_id
                            AND delivery.recipient_id = NEW.recipient_id AND delivery.delivered_at <= NEW.requested_at
                            AND contact.verified_email IS NOT NULL
                    )) THEN
                        RAISE EXCEPTION 'Statement email requires recorded delivery and a verified contact' USING ERRCODE = '23514';
                    END IF;
                    IF TG_OP = 'UPDATE' AND (OLD.submitted IS NOT NULL OR NEW.submitted IS NULL) THEN
                        RAISE EXCEPTION 'Statement email outcome can be recorded once' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id,
                        CASE WHEN TG_OP = 'INSERT' THEN 'statement_email.requested' ELSE 'statement_email.completed' END,
                        'billing_run', NEW.run_id::text, NULL, jsonb_build_object('recipientId', NEW.recipient_id, 'submitted', NEW.submitted));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_statement_email_audit() FROM PUBLIC;
                CREATE TRIGGER statement_email_audit AFTER INSERT OR UPDATE ON komunidad.statement_email_attempts
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_statement_email_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain statement email audit history with a forward migration.");
    }
}
