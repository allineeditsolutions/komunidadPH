using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ResidentVisitorPasses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "visitor_code_keys",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    protected_key = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_visitor_code_keys", x => x.tenant_id);
                    table.ForeignKey(
                        name: "FK_visitor_code_keys_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "visitor_passes",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    host_id = table.Column<Guid>(type: "uuid", nullable: false),
                    visitor_name_protected = table.Column<string>(type: "text", nullable: false),
                    code_protected = table.Column<string>(type: "text", nullable: false),
                    code_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    visit_on = table.Column<DateOnly>(type: "date", nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_visitor_passes", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_visitor_pass_credentials", "token_hash ~ '^[0-9a-f]{64}$' AND code_hash ~ '^[0-9a-f]{64}$'\nAND length(visitor_name_protected) BETWEEN 1 AND 4096 AND length(code_protected) BETWEEN 1 AND 1024");
                    table.CheckConstraint("ck_visitor_pass_window", "visit_on = (starts_at AT TIME ZONE 'Asia/Manila')::date\nAND visit_on = ((ends_at - interval '1 microsecond') AT TIME ZONE 'Asia/Manila')::date\nAND starts_at < ends_at AND created_at < ends_at\nAND (revoked_at IS NULL OR revoked_at >= created_at)");
                    table.ForeignKey(
                        name: "FK_visitor_passes_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalSchema: "komunidad",
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_visitor_passes_tenant_id_host_id_sequence",
                schema: "komunidad",
                table: "visitor_passes",
                columns: new[] { "tenant_id", "host_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_visitor_passes_tenant_id_token_hash",
                schema: "komunidad",
                table: "visitor_passes",
                columns: new[] { "tenant_id", "token_hash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_visitor_passes_tenant_id_unit_id",
                schema: "komunidad",
                table: "visitor_passes",
                columns: new[] { "tenant_id", "unit_id" });

            migrationBuilder.CreateIndex(
                name: "ux_visitor_pass_code_per_day",
                schema: "komunidad",
                table: "visitor_passes",
                columns: new[] { "tenant_id", "visit_on", "code_hash" },
                unique: true);
            migrationBuilder.Sql("""
                ALTER TABLE komunidad.visitor_code_keys ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.visitor_code_keys FORCE ROW LEVEL SECURITY;
                CREATE POLICY visitor_key_tenant ON komunidad.visitor_code_keys
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.visitor_code_keys TO komunidad_app;
                ALTER TABLE komunidad.visitor_passes ADD CONSTRAINT fk_visitor_pass_code_key
                    FOREIGN KEY (tenant_id) REFERENCES komunidad.visitor_code_keys (tenant_id) ON DELETE RESTRICT;
                ALTER TABLE komunidad.visitor_passes ADD CONSTRAINT fk_visitor_pass_host
                    FOREIGN KEY (host_id) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;

                ALTER TABLE komunidad.visitor_passes ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.visitor_passes FORCE ROW LEVEL SECURITY;
                CREATE POLICY visitor_pass_host ON komunidad.visitor_passes
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND host_id = nullif(current_setting('app.actor_id', true), '')::uuid AND EXISTS (
                            SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = visitor_passes.tenant_id AND m.user_id = visitor_passes.host_id
                                AND m.role IN ('Owner', 'Resident') AND NOT m.is_revoked AND m.starts_at <= statement_timestamp()
                                AND (m.ends_at IS NULL OR m.ends_at > statement_timestamp())
                        ));
                GRANT SELECT, INSERT ON komunidad.visitor_passes TO komunidad_app;
                GRANT UPDATE (revoked_at) ON komunidad.visitor_passes TO komunidad_app;
                CREATE TRIGGER preserve_visitor_passes BEFORE DELETE OR TRUNCATE ON komunidad.visitor_passes
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_visitor_pass() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                    captured_on date := (NEW.created_at AT TIME ZONE 'Asia/Manila')::date;
                BEGIN
                    IF actor_id IS NULL OR NEW.host_id IS DISTINCT FROM actor_id THEN
                        RAISE EXCEPTION 'Visitor passes require the host' USING ERRCODE = '42501';
                    END IF;
                    IF TG_OP = 'INSERT' THEN
                        IF NEW.revoked_at IS NOT NULL OR NOT EXISTS (
                            SELECT 1 FROM komunidad.memberships AS m
                            JOIN komunidad.unit_grants AS g ON g.tenant_id = m.tenant_id AND g.user_id = m.user_id AND g.role = m.role
                            WHERE m.tenant_id = NEW.tenant_id AND m.user_id = actor_id AND g.unit_id = NEW.unit_id
                                AND NOT m.is_revoked AND m.starts_at <= NEW.created_at AND (m.ends_at IS NULL OR m.ends_at >= NEW.ends_at)
                                AND g.revoked_at IS NULL AND g.starts_at <= NEW.created_at AND (g.ends_at IS NULL OR g.ends_at >= NEW.ends_at)
                                AND (m.role = 'Owner' OR (m.role = 'Resident' AND EXISTS (
                                    SELECT 1 FROM komunidad.unit_occupancies AS term WHERE term.tenant_id = g.tenant_id AND term.unit_id = g.unit_id
                                        AND term.resident_grant_id = g.id AND term.relation = 'Tenant'
                                        AND term.starts_on <= least(captured_on, NEW.visit_on) AND term.ends_on > greatest(captured_on, NEW.visit_on)
                                )))
                        ) THEN RAISE EXCEPTION 'Visitor pass requires unit access through the visit window' USING ERRCODE = '23514'; END IF;
                    ELSE
                        IF OLD.revoked_at IS NOT NULL OR NEW.revoked_at IS NULL OR NEW.revoked_at >= OLD.ends_at OR
                            (to_jsonb(OLD) - 'revoked_at') IS DISTINCT FROM (to_jsonb(NEW) - 'revoked_at') THEN
                            RAISE EXCEPTION 'Visitor passes are immutable except for revocation' USING ERRCODE = '23514';
                        END IF;
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id,
                        CASE WHEN TG_OP = 'INSERT' THEN 'visitor_pass.created' ELSE 'visitor_pass.revoked' END,
                        'visitor_pass', NEW.id::text, NULL, jsonb_build_object('unitId', NEW.unit_id, 'startsAt', NEW.starts_at,
                            'endsAt', NEW.ends_at, 'revokedAt', NEW.revoked_at));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_visitor_pass() FROM PUBLIC;
                CREATE TRIGGER audit_visitor_pass AFTER INSERT OR UPDATE ON komunidad.visitor_passes
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_visitor_pass();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain visitor pass audit history with a forward migration.");
    }
}
