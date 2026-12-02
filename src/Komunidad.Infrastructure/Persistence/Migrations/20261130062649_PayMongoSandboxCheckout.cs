using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PayMongoSandboxCheckout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sandbox_checkouts",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    amount_centavos = table.Column<long>(type: "bigint", nullable: false),
                    fee_centavos = table.Column<long>(type: "bigint", nullable: false),
                    fee_schedule_version = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    provider_session_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    checkout_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sandbox_checkouts", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_sandbox_checkout_amount", "amount_centavos > 0 AND fee_centavos >= 0 AND amount_centavos <= 9000000000000000 - fee_centavos");
                    table.CheckConstraint("ck_sandbox_checkout_method", "method = 'qrph'");
                    table.CheckConstraint("ck_sandbox_checkout_status", "(status IN ('Opening', 'Unconfirmed') AND provider_session_id IS NULL AND checkout_url IS NULL)\nOR (status = 'Ready' AND provider_session_id IS NOT NULL AND checkout_url IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_sandbox_checkouts_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalSchema: "komunidad",
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sandbox_checkouts_tenant_id_unit_id",
                schema: "komunidad",
                table: "sandbox_checkouts",
                columns: new[] { "tenant_id", "unit_id" });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.sandbox_checkouts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.sandbox_checkouts FORCE ROW LEVEL SECURITY;
                CREATE POLICY own_sandbox_checkout ON komunidad.sandbox_checkouts
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND payer_id = nullif(current_setting('app.actor_id', true), '')::uuid
                        AND EXISTS (SELECT 1 FROM komunidad.memberships AS member
                            WHERE member.tenant_id = sandbox_checkouts.tenant_id AND member.user_id = sandbox_checkouts.payer_id
                                AND member.role IN ('Owner', 'Resident') AND NOT member.is_revoked
                                AND member.starts_at <= statement_timestamp()
                                AND (member.ends_at IS NULL OR member.ends_at > statement_timestamp())));
                GRANT SELECT, INSERT ON komunidad.sandbox_checkouts TO komunidad_app;
                GRANT UPDATE (status, provider_session_id, checkout_url) ON komunidad.sandbox_checkouts TO komunidad_app;

                CREATE FUNCTION komunidad.capture_sandbox_checkout() RETURNS trigger
                    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        IF NEW.status <> 'Opening' THEN
                            RAISE EXCEPTION 'Checkout must start in Opening' USING ERRCODE = '23514';
                        END IF;
                        PERFORM komunidad.append_audit(NEW.tenant_id, 'sandbox_checkout.accepted', 'sandbox_checkout',
                            NEW.id::text, NULL, jsonb_build_object('unit_id', NEW.unit_id, 'method', NEW.method,
                            'amount_centavos', NEW.amount_centavos, 'fee_centavos', NEW.fee_centavos,
                            'fee_schedule_version', NEW.fee_schedule_version));
                    ELSE
                        IF OLD.status <> 'Opening' OR NEW.status NOT IN ('Ready', 'Unconfirmed') THEN
                            RAISE EXCEPTION 'Checkout outcome can only be recorded once' USING ERRCODE = '23514';
                        END IF;
                        PERFORM komunidad.append_audit(NEW.tenant_id, 'sandbox_checkout.session_recorded', 'sandbox_checkout',
                            NEW.id::text, jsonb_build_object('status', OLD.status), jsonb_build_object('status', NEW.status));
                    END IF;
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_sandbox_checkout() FROM PUBLIC;
                CREATE TRIGGER audit_sandbox_checkout AFTER INSERT OR UPDATE ON komunidad.sandbox_checkouts
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_sandbox_checkout();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sandbox_checkouts",
                schema: "komunidad");
            migrationBuilder.Sql("DROP FUNCTION komunidad.capture_sandbox_checkout()");
        }
    }
}
