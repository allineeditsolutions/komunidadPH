using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OfficePaymentReversals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_office_payments_tenant_id_unit_id_id",
                schema: "komunidad",
                table: "office_payments",
                columns: new[] { "tenant_id", "unit_id", "id" });

            migrationBuilder.CreateTable(
                name: "office_payment_reversals",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount_centavos = table.Column<long>(type: "bigint", nullable: false),
                    effective_on = table.Column<DateOnly>(type: "date", nullable: false),
                    reason = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    posted_by = table.Column<Guid>(type: "uuid", nullable: false),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_office_payment_reversals", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_office_payment_reversal_amount", "amount_centavos BETWEEN 1 AND 9000000000000");
                    table.CheckConstraint("ck_office_payment_reversal_date", "isfinite(posted_at) AND effective_on = (posted_at AT TIME ZONE 'Asia/Manila')::date");
                    table.CheckConstraint("ck_office_payment_reversal_reason", "length(btrim(reason)) > 0 AND reason !~ '[[:cntrl:]]'");
                    table.ForeignKey(
                        name: "FK_office_payment_reversals_office_payments_tenant_id_unit_id_~",
                        columns: x => new { x.tenant_id, x.unit_id, x.payment_id },
                        principalSchema: "komunidad",
                        principalTable: "office_payments",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_office_payment_reversals_tenant_id_payment_id",
                schema: "komunidad",
                table: "office_payment_reversals",
                columns: new[] { "tenant_id", "payment_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_office_payment_reversals_tenant_id_unit_id_effective_on",
                schema: "komunidad",
                table: "office_payment_reversals",
                columns: new[] { "tenant_id", "unit_id", "effective_on" });

            migrationBuilder.CreateIndex(
                name: "IX_office_payment_reversals_tenant_id_unit_id_payment_id",
                schema: "komunidad",
                table: "office_payment_reversals",
                columns: new[] { "tenant_id", "unit_id", "payment_id" });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.office_payment_reversals ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.office_payment_reversals FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.office_payment_reversals
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.office_payment_reversals TO komunidad_app;
                ALTER TABLE komunidad.office_payment_reversals ADD CONSTRAINT fk_office_payment_reversal_poster
                    FOREIGN KEY (posted_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_office_payment_reversal BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.office_payment_reversals
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_office_payment_reversal_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NEW.posted_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid
                        OR NOT EXISTS (
                            SELECT 1 FROM komunidad.memberships AS member
                            WHERE member.tenant_id = NEW.tenant_id AND member.user_id = NEW.posted_by
                                AND member.role = 'Treasurer' AND NOT member.is_revoked
                                AND member.starts_at <= NEW.posted_at AND (member.ends_at IS NULL OR member.ends_at > NEW.posted_at)
                        ) THEN
                        RAISE EXCEPTION 'Office payment reversal requires the treasurer' USING ERRCODE = '42501';
                    END IF;
                    IF NOT EXISTS (
                        SELECT 1 FROM komunidad.office_payments AS payment
                        WHERE payment.tenant_id = NEW.tenant_id AND payment.unit_id = NEW.unit_id AND payment.id = NEW.payment_id
                            AND payment.amount_centavos = NEW.amount_centavos AND payment.posted_at <= NEW.posted_at
                    ) THEN
                        RAISE EXCEPTION 'Office payment reversal must offset its original payment' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'office_payment.reversed', 'office_payment_reversal', NEW.id::text, NULL,
                        jsonb_build_object('unitId', NEW.unit_id, 'paymentId', NEW.payment_id,
                            'amountCentavos', NEW.amount_centavos, 'effectiveOn', NEW.effective_on));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_office_payment_reversal_audit() FROM PUBLIC;
                CREATE TRIGGER office_payment_reversal_audit AFTER INSERT ON komunidad.office_payment_reversals
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_office_payment_reversal_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain posted office payment reversals with a forward migration.");
    }
}
