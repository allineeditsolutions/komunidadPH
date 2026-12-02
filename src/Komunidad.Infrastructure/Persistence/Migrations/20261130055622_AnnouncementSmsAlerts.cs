using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AnnouncementSmsAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "announcement_sms_attempts",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    announcement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recipient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_announcement_sms_attempts", x => new { x.tenant_id, x.announcement_id, x.recipient_id });
                    table.CheckConstraint("ck_announcement_sms_outcome", "outcome IS NULL OR outcome IN ('Submitted', 'Unconfirmed', 'Skipped')");
                    table.ForeignKey(
                        name: "FK_announcement_sms_attempts_announcements_tenant_id_announcem~",
                        columns: x => new { x.tenant_id, x.announcement_id },
                        principalSchema: "komunidad",
                        principalTable: "announcements",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });
            migrationBuilder.Sql("""
                CREATE POLICY announcement_sms_contact_lookup ON komunidad.resident_mobile_contacts FOR SELECT TO komunidad_migrator
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid AND verified_number IS NOT NULL);
                CREATE POLICY announcement_sms_consent_lookup ON komunidad.resident_consents FOR SELECT TO komunidad_migrator
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid AND community_updates);

                CREATE FUNCTION komunidad.announcement_sms_targets(p_notice uuid, p_at timestamptz)
                RETURNS TABLE (recipient_id uuid, verified_number text)
                LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                    SELECT contact.user_id, contact.verified_number
                    FROM komunidad.announcements AS notice
                    JOIN komunidad.resident_mobile_contacts AS contact ON contact.tenant_id = notice.tenant_id
                    WHERE notice.tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND notice.id = p_notice AND notice.published_at <= p_at AND notice.withdrawn_at IS NULL
                        AND contact.verified_number IS NOT NULL
                        AND EXISTS (SELECT 1 FROM komunidad.memberships AS officer
                            WHERE officer.tenant_id = notice.tenant_id
                                AND officer.user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                                AND officer.role IN ('AssociationAdmin', 'Treasurer', 'BoardMember') AND NOT officer.is_revoked
                                AND officer.starts_at <= p_at AND officer.starts_at <= statement_timestamp()
                                AND (officer.ends_at IS NULL OR (officer.ends_at > p_at AND officer.ends_at > statement_timestamp())))
                        AND (notice.emergency OR EXISTS (SELECT 1 FROM komunidad.resident_consents AS consent
                            WHERE consent.tenant_id = contact.tenant_id AND consent.user_id = contact.user_id AND consent.community_updates))
                        AND EXISTS (SELECT 1 FROM komunidad.memberships AS member
                            WHERE member.tenant_id = contact.tenant_id AND member.user_id = contact.user_id
                                AND NOT member.is_revoked AND member.starts_at <= p_at
                                AND (member.ends_at IS NULL OR member.ends_at > p_at)
                                AND (member.role = 'Owner' OR (member.role = 'Resident' AND EXISTS (
                                    SELECT 1 FROM komunidad.unit_grants AS grant_row
                                    JOIN komunidad.unit_occupancies AS term ON term.tenant_id = grant_row.tenant_id
                                        AND term.unit_id = grant_row.unit_id AND term.resident_grant_id = grant_row.id
                                    WHERE grant_row.tenant_id = member.tenant_id AND grant_row.user_id = member.user_id
                                        AND grant_row.role = 'Resident' AND grant_row.revoked_at IS NULL AND grant_row.starts_at <= p_at
                                        AND (grant_row.ends_at IS NULL OR grant_row.ends_at > p_at) AND term.relation = 'Tenant'
                                        AND term.starts_on <= (p_at AT TIME ZONE 'Asia/Manila')::date
                                        AND term.ends_on > (p_at AT TIME ZONE 'Asia/Manila')::date
                                ))));
                $$;
                REVOKE ALL ON FUNCTION komunidad.announcement_sms_targets(uuid, timestamptz) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.announcement_sms_targets(uuid, timestamptz) TO komunidad_app;

                ALTER TABLE komunidad.announcement_sms_attempts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.announcement_sms_attempts FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.announcement_sms_attempts
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.announcement_sms_attempts TO komunidad_app;
                GRANT UPDATE (outcome) ON komunidad.announcement_sms_attempts TO komunidad_app;
                ALTER TABLE komunidad.announcement_sms_attempts ADD CONSTRAINT fk_announcement_sms_requester
                    FOREIGN KEY (requested_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.announcement_sms_attempts ADD CONSTRAINT fk_announcement_sms_recipient
                    FOREIGN KEY (recipient_id) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_announcement_sms BEFORE DELETE OR TRUNCATE ON komunidad.announcement_sms_attempts
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_announcement_sms_attempt() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NEW.requested_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid THEN
                        RAISE EXCEPTION 'Announcement SMS outcomes require their requesting actor' USING ERRCODE = '42501';
                    END IF;
                    IF TG_OP = 'INSERT' AND (NEW.outcome IS NOT NULL OR NOT EXISTS (
                        SELECT 1 FROM komunidad.announcement_sms_targets(NEW.announcement_id, NEW.requested_at) AS target
                            WHERE target.recipient_id = NEW.recipient_id
                    )) THEN
                        RAISE EXCEPTION 'Announcement SMS requires an eligible verified recipient' USING ERRCODE = '23514';
                    END IF;
                    IF TG_OP = 'UPDATE' AND (OLD.outcome IS NOT NULL OR NEW.outcome IS NULL OR
                        (to_jsonb(OLD) - 'outcome') IS DISTINCT FROM (to_jsonb(NEW) - 'outcome')) THEN
                        RAISE EXCEPTION 'Announcement SMS outcome can be recorded once' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id,
                        CASE WHEN TG_OP = 'INSERT' THEN 'announcement_sms.requested' ELSE 'announcement_sms.completed' END,
                        'announcement', NEW.announcement_id::text, NULL,
                        jsonb_build_object('recipientId', NEW.recipient_id, 'outcome', NEW.outcome));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_announcement_sms_attempt() FROM PUBLIC;
                CREATE TRIGGER audit_announcement_sms_attempt AFTER INSERT OR UPDATE ON komunidad.announcement_sms_attempts
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_announcement_sms_attempt();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain announcement SMS audit history with a forward migration.");
    }
}
