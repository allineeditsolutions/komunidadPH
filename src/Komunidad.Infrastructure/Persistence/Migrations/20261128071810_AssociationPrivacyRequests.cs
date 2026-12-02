using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssociationPrivacyRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "privacy_requests",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    protected_details = table.Column<string>(type: "text", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    protected_response = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_privacy_requests", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_privacy_request_closure", "(closed_by IS NULL AND closed_at IS NULL AND outcome IS NULL AND protected_response IS NULL)\nOR (closed_by IS NOT NULL AND closed_at IS NOT NULL AND closed_at >= requested_at\n    AND outcome IS NOT NULL AND outcome IN ('Resolved', 'Declined')\n    AND protected_response IS NOT NULL AND length(protected_response) BETWEEN 1 AND 16384)");
                    table.CheckConstraint("ck_privacy_request_details", "kind IN ('Access', 'Correction', 'Export') AND length(protected_details) BETWEEN 1 AND 16384");
                    table.ForeignKey(
                        name: "FK_privacy_requests_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_privacy_requests_tenant_id_requested_by_sequence",
                schema: "komunidad",
                table: "privacy_requests",
                columns: new[] { "tenant_id", "requested_by", "sequence" });

            migrationBuilder.CreateIndex(
                name: "IX_privacy_requests_tenant_id_sequence",
                schema: "komunidad",
                table: "privacy_requests",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.privacy_requests ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.privacy_requests FORCE ROW LEVEL SECURITY;
                CREATE POLICY request_participants ON komunidad.privacy_requests
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid AND EXISTS (
                        SELECT 1 FROM komunidad.memberships m
                        WHERE m.tenant_id = privacy_requests.tenant_id
                            AND m.user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                            AND NOT m.is_revoked AND m.starts_at <= statement_timestamp()
                            AND (m.ends_at IS NULL OR m.ends_at > statement_timestamp())
                            AND (m.role = 'AssociationAdmin' OR (m.role IN ('Owner', 'Resident') AND m.user_id = privacy_requests.requested_by))
                    ));
                GRANT SELECT, INSERT ON komunidad.privacy_requests TO komunidad_app;
                GRANT UPDATE (closed_by, closed_at, outcome, protected_response) ON komunidad.privacy_requests TO komunidad_app;
                CREATE TRIGGER preserve_privacy_requests BEFORE DELETE OR TRUNCATE ON komunidad.privacy_requests
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_privacy_request() RETURNS trigger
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
                            (to_jsonb(OLD) - ARRAY['closed_by', 'closed_at', 'outcome', 'protected_response']) IS DISTINCT FROM
                            (to_jsonb(NEW) - ARRAY['closed_by', 'closed_at', 'outcome', 'protected_response']) THEN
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
                        jsonb_build_object('kind', NEW.kind, 'outcome', NEW.outcome, 'eventAt', event_at));
                    RETURN NEW;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_privacy_request() FROM PUBLIC;
                CREATE TRIGGER audit_privacy_request AFTER INSERT OR UPDATE ON komunidad.privacy_requests
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_privacy_request();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "privacy_requests",
                schema: "komunidad");
            migrationBuilder.Sql("DROP FUNCTION komunidad.capture_privacy_request()");
        }
    }
}
