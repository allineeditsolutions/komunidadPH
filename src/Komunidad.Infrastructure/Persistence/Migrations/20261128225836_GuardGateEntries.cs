using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GuardGateEntries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "gate_entries",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pass_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guard_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    entered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gate_entries", x => new { x.tenant_id, x.pass_id });
                    table.ForeignKey(
                        name: "FK_gate_entries_visitor_passes_tenant_id_pass_id",
                        columns: x => new { x.tenant_id, x.pass_id },
                        principalSchema: "komunidad",
                        principalTable: "visitor_passes",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_gate_entries_tenant_id_entered_at",
                schema: "komunidad",
                table: "gate_entries",
                columns: new[] { "tenant_id", "entered_at" });

            migrationBuilder.CreateIndex(
                name: "IX_gate_entries_tenant_id_operation_id",
                schema: "komunidad",
                table: "gate_entries",
                columns: new[] { "tenant_id", "operation_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_gate_entries_tenant_id_sequence",
                schema: "komunidad",
                table: "gate_entries",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);
            migrationBuilder.Sql("""
                CREATE POLICY visitor_pass_guard_read ON komunidad.visitor_passes FOR SELECT
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid AND EXISTS (
                        SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = visitor_passes.tenant_id
                            AND m.user_id = nullif(current_setting('app.actor_id', true), '')::uuid AND m.role = 'Guard'
                            AND NOT m.is_revoked AND m.starts_at <= statement_timestamp()
                            AND (m.ends_at IS NULL OR m.ends_at > statement_timestamp())
                    ));
                ALTER TABLE komunidad.gate_entries ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.gate_entries FORCE ROW LEVEL SECURITY;
                CREATE POLICY gate_entry_guard ON komunidad.gate_entries
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid AND EXISTS (
                        SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = gate_entries.tenant_id
                            AND m.user_id = nullif(current_setting('app.actor_id', true), '')::uuid AND m.role = 'Guard'
                            AND NOT m.is_revoked AND m.starts_at <= statement_timestamp()
                            AND (m.ends_at IS NULL OR m.ends_at > statement_timestamp())
                    ));
                CREATE POLICY gate_entry_host ON komunidad.gate_entries FOR SELECT
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid AND EXISTS (
                        SELECT 1 FROM komunidad.visitor_passes p WHERE p.tenant_id = gate_entries.tenant_id AND p.id = gate_entries.pass_id
                            AND p.host_id = nullif(current_setting('app.actor_id', true), '')::uuid
                    ));
                GRANT SELECT, INSERT ON komunidad.gate_entries TO komunidad_app;
                ALTER TABLE komunidad.gate_entries ADD CONSTRAINT fk_gate_entry_guard
                    FOREIGN KEY (guard_id) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_gate_entries BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.gate_entries
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_gate_entry() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                    entry_day date := (NEW.entered_at AT TIME ZONE 'Asia/Manila')::date;
                    entry_unit uuid;
                BEGIN
                    IF actor_id IS NULL OR NEW.guard_id IS DISTINCT FROM actor_id OR NOT EXISTS (
                        SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = NEW.tenant_id AND m.user_id = actor_id
                            AND m.role = 'Guard' AND NOT m.is_revoked AND m.starts_at <= NEW.entered_at
                            AND (m.ends_at IS NULL OR m.ends_at > NEW.entered_at)
                    ) THEN RAISE EXCEPTION 'Gate entry requires an active guard' USING ERRCODE = '42501'; END IF;
                    SELECT p.unit_id INTO entry_unit FROM komunidad.visitor_passes p
                    WHERE p.tenant_id = NEW.tenant_id AND p.id = NEW.pass_id AND p.revoked_at IS NULL
                        AND p.created_at <= NEW.entered_at AND p.starts_at <= NEW.entered_at AND p.ends_at > NEW.entered_at
                        AND EXISTS (
                            SELECT 1 FROM komunidad.memberships m JOIN komunidad.unit_grants g
                                ON g.tenant_id = m.tenant_id AND g.user_id = m.user_id AND g.role = m.role
                            WHERE m.tenant_id = p.tenant_id AND m.user_id = p.host_id AND NOT m.is_revoked
                                AND m.starts_at <= NEW.entered_at AND (m.ends_at IS NULL OR m.ends_at >= p.ends_at)
                                AND g.unit_id = p.unit_id AND g.revoked_at IS NULL AND g.starts_at <= NEW.entered_at
                                AND (g.ends_at IS NULL OR g.ends_at >= p.ends_at)
                                AND (m.role = 'Owner' OR (m.role = 'Resident' AND EXISTS (
                                    SELECT 1 FROM komunidad.unit_occupancies term WHERE term.tenant_id = g.tenant_id
                                        AND term.unit_id = g.unit_id AND term.resident_grant_id = g.id AND term.relation = 'Tenant'
                                        AND term.starts_on <= entry_day AND term.ends_on > entry_day
                                )))
                        );
                    IF entry_unit IS NULL THEN RAISE EXCEPTION 'Gate entry requires a currently eligible visitor pass' USING ERRCODE = '23514'; END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'visitor_pass.entry_recorded', 'visitor_pass', NEW.pass_id::text, NULL,
                        jsonb_build_object('unitId', entry_unit, 'enteredAt', NEW.entered_at));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_gate_entry() FROM PUBLIC;
                CREATE TRIGGER audit_gate_entry AFTER INSERT ON komunidad.gate_entries
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_gate_entry();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain gate entry and audit history with a forward migration.");
    }
}
