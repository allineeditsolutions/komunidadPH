using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OfficerTurnover : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "officer_turnovers",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    outgoing_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    successor_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    effective_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    successor_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_officer_turnovers", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_turnover_dates", "successor_ends_at > effective_at AND (cancelled_at IS NULL OR cancelled_at < effective_at)");
                    table.CheckConstraint("ck_turnover_participants", "outgoing_user_id <> successor_user_id");
                    table.ForeignKey(
                        name: "FK_officer_turnovers_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_officer_turnovers_tenant_id_outgoing_user_id_role_effective~",
                schema: "komunidad",
                table: "officer_turnovers",
                columns: new[] { "tenant_id", "outgoing_user_id", "role", "effective_at" },
                unique: true,
                filter: "cancelled_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_officer_turnovers_tenant_id_sequence",
                schema: "komunidad",
                table: "officer_turnovers",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.officer_turnovers ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.officer_turnovers FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.officer_turnovers
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT, UPDATE (cancelled_at) ON komunidad.officer_turnovers TO komunidad_app;

                CREATE FUNCTION komunidad.capture_turnover_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF TG_OP = 'UPDATE' AND (OLD.cancelled_at IS NOT NULL OR NEW.cancelled_at IS NULL) THEN
                        RAISE EXCEPTION 'A turnover can only be cancelled once' USING ERRCODE = '42501';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id,
                        CASE WHEN TG_OP = 'INSERT' THEN 'officer_turnover.scheduled' ELSE 'officer_turnover.cancelled' END,
                        'officer_turnover', NEW.id::text, NULL,
                        jsonb_build_object('role', NEW.role, 'outgoingUserId', NEW.outgoing_user_id,
                            'successorUserId', NEW.successor_user_id,
                            'effectiveAtMicros', (extract(epoch FROM NEW.effective_at) * 1000000)::bigint,
                            'successorEndsAtMicros', (extract(epoch FROM NEW.successor_ends_at) * 1000000)::bigint,
                            'cancelledAtMicros', (extract(epoch FROM NEW.cancelled_at) * 1000000)::bigint));
                    RETURN NULL;
                END;
                $$;
                REVOKE ALL ON FUNCTION komunidad.capture_turnover_audit() FROM PUBLIC;
                CREATE TRIGGER officer_turnover_audit AFTER INSERT OR UPDATE ON komunidad.officer_turnovers
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_turnover_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Retain officer turnover history with a forward migration.");
        }
    }
}
