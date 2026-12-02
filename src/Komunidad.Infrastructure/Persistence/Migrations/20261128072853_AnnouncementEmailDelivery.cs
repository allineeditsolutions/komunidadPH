using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AnnouncementEmailDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "announcement_email_attempts",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    announcement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recipient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    submitted = table.Column<bool>(type: "boolean", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_announcement_email_attempts", x => new { x.tenant_id, x.announcement_id, x.recipient_id });
                    table.ForeignKey(
                        name: "FK_announcement_email_attempts_announcements_tenant_id_announc~",
                        columns: x => new { x.tenant_id, x.announcement_id },
                        principalSchema: "komunidad",
                        principalTable: "announcements",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });
            migrationBuilder.Sql("""
                ALTER TABLE komunidad.announcement_email_attempts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.announcement_email_attempts FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.announcement_email_attempts
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.announcement_email_attempts TO komunidad_app;
                GRANT UPDATE (submitted) ON komunidad.announcement_email_attempts TO komunidad_app;
                ALTER TABLE komunidad.announcement_email_attempts ADD CONSTRAINT fk_announcement_email_requester
                    FOREIGN KEY (requested_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.announcement_email_attempts ADD CONSTRAINT fk_announcement_email_recipient
                    FOREIGN KEY (recipient_id) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_announcement_email BEFORE DELETE OR TRUNCATE ON komunidad.announcement_email_attempts
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_announcement_email() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    local_day date := (NEW.requested_at AT TIME ZONE 'Asia/Manila')::date;
                BEGIN
                    IF NEW.requested_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid
                        OR NOT EXISTS (
                            SELECT 1 FROM komunidad.memberships AS officer
                            WHERE officer.tenant_id = NEW.tenant_id AND officer.user_id = NEW.requested_by AND NOT officer.is_revoked
                                AND officer.role IN ('AssociationAdmin', 'Treasurer', 'BoardMember') AND officer.starts_at <= NEW.requested_at
                                AND (officer.ends_at IS NULL OR officer.ends_at > NEW.requested_at)
                        ) THEN RAISE EXCEPTION 'Announcement email requires a publishing officer' USING ERRCODE = '42501'; END IF;

                    IF TG_OP = 'INSERT' AND (NEW.submitted IS NOT NULL OR NOT EXISTS (
                        SELECT 1 FROM komunidad.announcements AS notice
                        JOIN komunidad.billing_contacts AS contact ON contact.tenant_id = notice.tenant_id
                            AND contact.user_id = NEW.recipient_id AND contact.verified_email IS NOT NULL
                        JOIN komunidad.memberships AS member ON member.tenant_id = notice.tenant_id AND member.user_id = contact.user_id
                        WHERE notice.tenant_id = NEW.tenant_id AND notice.id = NEW.announcement_id
                            AND notice.published_at <= NEW.requested_at AND notice.withdrawn_at IS NULL
                            AND NOT member.is_revoked AND member.starts_at <= NEW.requested_at
                            AND (member.ends_at IS NULL OR member.ends_at > NEW.requested_at)
                            AND (member.role = 'Owner' OR (member.role = 'Resident' AND EXISTS (
                                SELECT 1 FROM komunidad.unit_grants AS grant_row
                                JOIN komunidad.unit_occupancies AS term ON term.tenant_id = grant_row.tenant_id
                                    AND term.unit_id = grant_row.unit_id AND term.resident_grant_id = grant_row.id
                                WHERE grant_row.tenant_id = member.tenant_id AND grant_row.user_id = member.user_id
                                    AND grant_row.role = 'Resident' AND grant_row.revoked_at IS NULL
                                    AND grant_row.starts_at <= NEW.requested_at AND (grant_row.ends_at IS NULL OR grant_row.ends_at > NEW.requested_at)
                                    AND term.relation = 'Tenant' AND term.starts_on <= local_day AND term.ends_on > local_day
                            )))
                    )) THEN RAISE EXCEPTION 'Announcement email requires an eligible verified recipient' USING ERRCODE = '23514'; END IF;

                    IF TG_OP = 'UPDATE' AND (OLD.submitted IS NOT NULL OR NEW.submitted IS NULL OR
                        (to_jsonb(OLD) - 'submitted') IS DISTINCT FROM (to_jsonb(NEW) - 'submitted')) THEN
                        RAISE EXCEPTION 'Announcement email outcome can be recorded once' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id,
                        CASE WHEN TG_OP = 'INSERT' THEN 'announcement_email.requested' ELSE 'announcement_email.completed' END,
                        'announcement', NEW.announcement_id::text, NULL,
                        jsonb_build_object('recipientId', NEW.recipient_id, 'submitted', NEW.submitted));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_announcement_email() FROM PUBLIC;
                CREATE TRIGGER audit_announcement_email AFTER INSERT OR UPDATE ON komunidad.announcement_email_attempts
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_announcement_email();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain announcement email audit history with a forward migration.");
    }
}
