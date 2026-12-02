using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GuardGateExits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "gate_exits",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pass_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guard_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    exited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gate_exits", x => new { x.tenant_id, x.pass_id });
                    table.ForeignKey(
                        name: "FK_gate_exits_gate_entries_tenant_id_pass_id",
                        columns: x => new { x.tenant_id, x.pass_id },
                        principalSchema: "komunidad",
                        principalTable: "gate_entries",
                        principalColumns: new[] { "tenant_id", "pass_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_gate_exits_tenant_id_exited_at",
                schema: "komunidad",
                table: "gate_exits",
                columns: new[] { "tenant_id", "exited_at" });

            migrationBuilder.CreateIndex(
                name: "IX_gate_exits_tenant_id_operation_id",
                schema: "komunidad",
                table: "gate_exits",
                columns: new[] { "tenant_id", "operation_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_gate_exits_tenant_id_sequence",
                schema: "komunidad",
                table: "gate_exits",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);
            migrationBuilder.Sql("""
                ALTER TABLE komunidad.gate_exits ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.gate_exits FORCE ROW LEVEL SECURITY;
                CREATE POLICY gate_exit_guard ON komunidad.gate_exits
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid AND EXISTS (
                        SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = gate_exits.tenant_id
                            AND m.user_id = nullif(current_setting('app.actor_id', true), '')::uuid AND m.role = 'Guard'
                            AND NOT m.is_revoked AND m.starts_at <= statement_timestamp()
                            AND (m.ends_at IS NULL OR m.ends_at > statement_timestamp())
                    ));
                CREATE POLICY gate_exit_host ON komunidad.gate_exits FOR SELECT
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid AND EXISTS (
                        SELECT 1 FROM komunidad.visitor_passes p WHERE p.tenant_id = gate_exits.tenant_id AND p.id = gate_exits.pass_id
                            AND p.host_id = nullif(current_setting('app.actor_id', true), '')::uuid
                    ));
                GRANT SELECT, INSERT ON komunidad.gate_exits TO komunidad_app;
                ALTER TABLE komunidad.gate_exits ADD CONSTRAINT fk_gate_exit_guard
                    FOREIGN KEY (guard_id) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_gate_exits BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.gate_exits
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_gate_exit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                    entry_time timestamptz;
                BEGIN
                    IF actor_id IS NULL OR NEW.guard_id IS DISTINCT FROM actor_id OR NOT EXISTS (
                        SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = NEW.tenant_id AND m.user_id = actor_id
                            AND m.role = 'Guard' AND NOT m.is_revoked AND m.starts_at <= NEW.exited_at
                            AND (m.ends_at IS NULL OR m.ends_at > NEW.exited_at)
                    ) THEN RAISE EXCEPTION 'Gate exit requires an active guard' USING ERRCODE = '42501'; END IF;
                    SELECT e.entered_at INTO entry_time FROM komunidad.gate_entries e
                    WHERE e.tenant_id = NEW.tenant_id AND e.pass_id = NEW.pass_id;
                    IF entry_time IS NULL OR NEW.exited_at < entry_time THEN
                        RAISE EXCEPTION 'Gate exit requires a prior entry' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'visitor_pass.exit_recorded', 'visitor_pass', NEW.pass_id::text, NULL,
                        jsonb_build_object('enteredAt', entry_time, 'exitedAt', NEW.exited_at));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_gate_exit() FROM PUBLIC;
                CREATE TRIGGER audit_gate_exit AFTER INSERT ON komunidad.gate_exits
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_gate_exit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain gate exit and audit history with a forward migration.");
    }
}
