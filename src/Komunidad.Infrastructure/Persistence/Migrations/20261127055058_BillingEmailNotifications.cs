using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BillingEmailNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "billing_contacts",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    verified_email = table.Column<string>(type: "text", nullable: true),
                    pending_email = table.Column<string>(type: "text", nullable: true),
                    code_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_billing_contacts", x => new { x.tenant_id, x.user_id });
                    table.CheckConstraint("ck_billing_contact_challenge", "(pending_email IS NULL AND code_hash IS NULL AND expires_at IS NULL)\nOR (pending_email IS NOT NULL AND code_hash IS NOT NULL AND code_hash ~ '^[0-9a-f]{64}$' AND expires_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_billing_contacts_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "deposit_decision_emails",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deposit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    submitted = table.Column<bool>(type: "boolean", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_deposit_decision_emails", x => new { x.tenant_id, x.deposit_id });
                    table.ForeignKey(
                        name: "FK_deposit_decision_emails_bank_deposit_decisions_tenant_id_de~",
                        columns: x => new { x.tenant_id, x.deposit_id },
                        principalSchema: "komunidad",
                        principalTable: "bank_deposit_decisions",
                        principalColumns: new[] { "tenant_id", "deposit_id" },
                        onDelete: ReferentialAction.Restrict);
                });
            migrationBuilder.Sql("""
                DO $$
                DECLARE table_name text;
                BEGIN
                    FOREACH table_name IN ARRAY ARRAY['billing_contacts', 'deposit_decision_emails'] LOOP
                        EXECUTE format('ALTER TABLE komunidad.%I ENABLE ROW LEVEL SECURITY', table_name);
                        EXECUTE format('ALTER TABLE komunidad.%I FORCE ROW LEVEL SECURITY', table_name);
                        EXECUTE format('CREATE POLICY tenant_isolation ON komunidad.%I
                            USING (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)
                            WITH CHECK (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)', table_name);
                        EXECUTE format('GRANT SELECT, INSERT ON komunidad.%I TO komunidad_app', table_name);
                    END LOOP;
                END; $$;
                GRANT UPDATE (verified_email, pending_email, code_hash, expires_at) ON komunidad.billing_contacts TO komunidad_app;
                GRANT UPDATE (submitted) ON komunidad.deposit_decision_emails TO komunidad_app;
                ALTER TABLE komunidad.billing_contacts ADD CONSTRAINT fk_billing_contact_user
                    FOREIGN KEY (user_id) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.deposit_decision_emails ADD CONSTRAINT fk_deposit_email_reviewer
                    FOREIGN KEY (requested_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_deposit_decision_email BEFORE DELETE OR TRUNCATE ON komunidad.deposit_decision_emails
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_billing_contact_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NEW.user_id IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid THEN
                        RAISE EXCEPTION 'Billing contacts require the account holder' USING ERRCODE = '42501';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'billing_contact.changed', 'billing_contact', NEW.user_id::text,
                        NULL, jsonb_build_object('verified', NEW.verified_email IS NOT NULL, 'pending', NEW.pending_email IS NOT NULL));
                    RETURN NULL;
                END; $$;
                CREATE FUNCTION komunidad.capture_deposit_email_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NEW.requested_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid
                        OR (TG_OP = 'INSERT' AND NOT EXISTS (
                            SELECT 1 FROM komunidad.memberships AS member
                            WHERE member.tenant_id = NEW.tenant_id AND member.user_id = NEW.requested_by
                                AND member.role IN ('Treasurer', 'PropertyManager') AND NOT member.is_revoked
                                AND member.starts_at <= NEW.requested_at AND (member.ends_at IS NULL OR member.ends_at > NEW.requested_at)
                        )) THEN
                        RAISE EXCEPTION 'Deposit email requires the authorized reviewer' USING ERRCODE = '42501';
                    END IF;
                    IF (TG_OP = 'INSERT' AND NEW.submitted IS NOT NULL)
                        OR (TG_OP = 'UPDATE' AND (OLD.submitted IS NOT NULL OR NEW.submitted IS NULL)) THEN
                        RAISE EXCEPTION 'Deposit email outcome can be recorded once' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id,
                        CASE WHEN TG_OP = 'INSERT' THEN 'deposit_email.requested' ELSE 'deposit_email.completed' END,
                        'bank_deposit', NEW.deposit_id::text, NULL, jsonb_build_object('submitted', NEW.submitted));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_billing_contact_audit() FROM PUBLIC;
                REVOKE ALL ON FUNCTION komunidad.capture_deposit_email_audit() FROM PUBLIC;
                CREATE TRIGGER billing_contact_audit AFTER INSERT OR UPDATE ON komunidad.billing_contacts
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_billing_contact_audit();
                CREATE TRIGGER deposit_email_audit AFTER INSERT OR UPDATE ON komunidad.deposit_decision_emails
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_deposit_email_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain verified contact and delivery history with a forward migration.");
    }
}
