using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssociationAnnouncements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "announcements",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    body = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    emergency = table.Column<bool>(type: "boolean", nullable: false),
                    published_by = table.Column<Guid>(type: "uuid", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    withdrawn_by = table.Column<Guid>(type: "uuid", nullable: true),
                    withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_announcements", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_announcement_text", "length(btrim(title)) > 0 AND length(btrim(body)) > 0");
                    table.CheckConstraint("ck_announcement_withdrawal", "(withdrawn_at IS NULL AND withdrawn_by IS NULL) OR\n(withdrawn_at IS NOT NULL AND withdrawn_by IS NOT NULL AND withdrawn_at >= published_at)");
                    table.ForeignKey(
                        name: "FK_announcements_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_announcements_tenant_id_sequence",
                schema: "komunidad",
                table: "announcements",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.announcements ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.announcements FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.announcements
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.announcements TO komunidad_app;
                GRANT UPDATE (withdrawn_by, withdrawn_at) ON komunidad.announcements TO komunidad_app;
                CREATE TRIGGER preserve_announcements BEFORE DELETE OR TRUNCATE ON komunidad.announcements
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_announcement() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                    event_at timestamptz;
                    event_actor uuid;
                    event_action text;
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        IF NEW.withdrawn_at IS NOT NULL THEN
                            RAISE EXCEPTION 'New announcements start published' USING ERRCODE = '23514';
                        END IF;
                        event_at := NEW.published_at;
                        event_actor := NEW.published_by;
                        event_action := 'announcement.published';
                    ELSE
                        IF OLD.withdrawn_at IS NOT NULL OR NEW.withdrawn_at IS NULL OR
                            (to_jsonb(OLD) - ARRAY['withdrawn_at', 'withdrawn_by']) IS DISTINCT FROM
                            (to_jsonb(NEW) - ARRAY['withdrawn_at', 'withdrawn_by']) THEN
                            RAISE EXCEPTION 'A published announcement can only be withdrawn' USING ERRCODE = '23514';
                        END IF;
                        event_at := NEW.withdrawn_at;
                        event_actor := NEW.withdrawn_by;
                        event_action := 'announcement.withdrawn';
                    END IF;
                    IF actor_id IS NULL OR event_actor IS DISTINCT FROM actor_id OR NOT EXISTS (
                        SELECT 1 FROM komunidad.memberships WHERE tenant_id = NEW.tenant_id AND user_id = actor_id
                            AND role IN ('AssociationAdmin', 'Treasurer', 'BoardMember') AND NOT is_revoked
                            AND starts_at <= event_at AND (ends_at IS NULL OR ends_at > event_at)
                    ) THEN RAISE EXCEPTION 'Announcements require an active publishing officer' USING ERRCODE = '42501'; END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, event_action, 'announcement', NEW.id::text, NULL,
                        jsonb_build_object('emergency', NEW.emergency, 'eventAt', event_at));
                    RETURN NEW;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_announcement() FROM PUBLIC;
                CREATE TRIGGER audit_announcement AFTER INSERT OR UPDATE ON komunidad.announcements
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_announcement();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "announcements",
                schema: "komunidad");
            migrationBuilder.Sql("DROP FUNCTION komunidad.capture_announcement()");
        }
    }
}
