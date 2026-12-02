using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CertifiedHoaMemberRosters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "certified_member_rosters",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    as_of = table.Column<DateOnly>(type: "date", nullable: false),
                    row_count = table.Column<int>(type: "integer", nullable: false),
                    reference_csv = table.Column<byte[]>(type: "bytea", nullable: false),
                    reference_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    captured_by = table.Column<Guid>(type: "uuid", nullable: false),
                    captured_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    signed_pdf = table.Column<byte[]>(type: "bytea", nullable: true),
                    certified_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    secretary = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    president = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_certified_member_rosters", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_member_roster_certification", "(recorded_at IS NULL AND recorded_by IS NULL AND secretary IS NULL AND president IS NULL AND signed_pdf IS NULL AND certified_sha256 IS NULL)\nOR (recorded_at IS NOT NULL AND recorded_at >= captured_at AND recorded_by IS NOT NULL AND secretary IS NOT NULL AND president IS NOT NULL\n    AND length(btrim(secretary)) > 0 AND length(btrim(president)) > 0\n    AND signed_pdf IS NOT NULL AND octet_length(signed_pdf) BETWEEN 6 AND 5242880 AND certified_sha256 IS NOT NULL\n    AND certified_sha256 = encode(sha256(signed_pdf), 'hex'))");
                    table.CheckConstraint("ck_member_roster_reference", "as_of = (captured_at AT TIME ZONE 'Asia/Manila')::date AND row_count >= 0\nAND octet_length(reference_csv) BETWEEN 1 AND 5242880 AND reference_sha256 = encode(sha256(reference_csv), 'hex')");
                    table.ForeignKey(
                        name: "FK_certified_member_rosters_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_certified_member_rosters_tenant_id_sequence",
                schema: "komunidad",
                table: "certified_member_rosters",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);
            migrationBuilder.Sql("""
                ALTER TABLE komunidad.certified_member_rosters ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.certified_member_rosters FORCE ROW LEVEL SECURITY;
                CREATE POLICY hoa_board_rosters ON komunidad.certified_member_rosters
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid AND EXISTS (
                        SELECT 1 FROM komunidad.memberships m JOIN komunidad.associations a ON a.tenant_id = m.tenant_id
                        WHERE m.tenant_id = certified_member_rosters.tenant_id AND a.association_type = 'Hoa'
                            AND m.user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                            AND m.role = 'BoardMember' AND NOT m.is_revoked AND m.starts_at <= statement_timestamp()
                            AND (m.ends_at IS NULL OR m.ends_at > statement_timestamp())
                    ));
                GRANT SELECT, INSERT ON komunidad.certified_member_rosters TO komunidad_app;
                GRANT UPDATE (signed_pdf, certified_sha256, secretary, president, recorded_by, recorded_at)
                    ON komunidad.certified_member_rosters TO komunidad_app;
                ALTER TABLE komunidad.certified_member_rosters ADD CONSTRAINT fk_member_roster_capturer
                    FOREIGN KEY (captured_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.certified_member_rosters ADD CONSTRAINT fk_member_roster_recorder
                    FOREIGN KEY (recorded_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_certified_rosters BEFORE DELETE OR TRUNCATE ON komunidad.certified_member_rosters
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_certified_roster() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                    event_actor uuid;
                    event_at timestamptz;
                    event_action text;
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        event_actor := NEW.captured_by;
                        event_at := NEW.captured_at;
                        event_action := 'member_roster.reference_captured';
                        IF NEW.recorded_at IS NOT NULL THEN
                            RAISE EXCEPTION 'A roster starts as a reference snapshot' USING ERRCODE = '23514';
                        END IF;
                    ELSE
                        event_actor := NEW.recorded_by;
                        event_at := NEW.recorded_at;
                        event_action := 'member_roster.signed_roster_recorded';
                        IF OLD.recorded_at IS NOT NULL OR NEW.recorded_at IS NULL OR
                            ROW(NEW.tenant_id, NEW.id, NEW.sequence, NEW.as_of, NEW.row_count, NEW.reference_csv, NEW.reference_sha256, NEW.captured_by, NEW.captured_at)
                            IS DISTINCT FROM ROW(OLD.tenant_id, OLD.id, OLD.sequence, OLD.as_of, OLD.row_count, OLD.reference_csv, OLD.reference_sha256, OLD.captured_by, OLD.captured_at) THEN
                            RAISE EXCEPTION 'Roster references and completed certifications are immutable' USING ERRCODE = '23514';
                        END IF;
                    END IF;
                    IF actor_id IS NULL OR event_actor IS DISTINCT FROM actor_id OR NOT EXISTS (
                        SELECT 1 FROM komunidad.memberships m JOIN komunidad.associations a ON a.tenant_id = m.tenant_id
                        WHERE m.tenant_id = NEW.tenant_id AND a.association_type = 'Hoa' AND m.user_id = actor_id
                            AND m.role = 'BoardMember' AND NOT m.is_revoked AND m.starts_at <= event_at
                            AND (m.ends_at IS NULL OR m.ends_at > event_at)
                    ) THEN RAISE EXCEPTION 'Roster certification requires the active HOA board member' USING ERRCODE = '42501'; END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, event_action, 'certified_member_roster', NEW.id::text, NULL,
                        jsonb_build_object('asOf', NEW.as_of, 'referenceRowCount', NEW.row_count, 'referenceSha256', NEW.reference_sha256,
                            'certifiedSha256', NEW.certified_sha256));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_certified_roster() FROM PUBLIC;
                CREATE TRIGGER audit_certified_roster AFTER INSERT OR UPDATE ON komunidad.certified_member_rosters
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_certified_roster();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain certified HOA rosters with a forward migration.");
    }
}
