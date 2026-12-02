using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OfficePaymentRecording : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "office_payments",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount_centavos = table.Column<long>(type: "bigint", nullable: false),
                    method = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    invoice_number = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    received_on = table.Column<DateOnly>(type: "date", nullable: false),
                    posted_by = table.Column<Guid>(type: "uuid", nullable: false),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_office_payments", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_office_payment_amount", "amount_centavos BETWEEN 1 AND 9000000000000");
                    table.CheckConstraint("ck_office_payment_date", "isfinite(posted_at) AND received_on = (posted_at AT TIME ZONE 'Asia/Manila')::date");
                    table.CheckConstraint("ck_office_payment_invoice", "invoice_number IS NULL OR (length(btrim(invoice_number)) > 0 AND invoice_number !~ '[[:cntrl:]]')");
                    table.CheckConstraint("ck_office_payment_method", "method IN ('Cash', 'Check')");
                    table.ForeignKey(
                        name: "FK_office_payments_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalSchema: "komunidad",
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_office_payments_tenant_id_unit_id_received_on",
                schema: "komunidad",
                table: "office_payments",
                columns: new[] { "tenant_id", "unit_id", "received_on" });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.office_payments ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.office_payments FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.office_payments
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.office_payments TO komunidad_app;
                ALTER TABLE komunidad.office_payments ADD CONSTRAINT fk_office_payment_poster
                    FOREIGN KEY (posted_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_office_payment BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.office_payments
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_office_payment_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NEW.posted_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid
                        OR NOT EXISTS (
                            SELECT 1 FROM komunidad.memberships AS member
                            WHERE member.tenant_id = NEW.tenant_id AND member.user_id = NEW.posted_by
                                AND member.role IN ('Treasurer', 'PropertyManager') AND NOT member.is_revoked
                                AND member.starts_at <= NEW.posted_at AND (member.ends_at IS NULL OR member.ends_at > NEW.posted_at)
                        ) THEN
                        RAISE EXCEPTION 'Office payment requires an authorized recorder' USING ERRCODE = '42501';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'office_payment.posted', 'office_payment', NEW.id::text, NULL,
                        jsonb_build_object('unitId', NEW.unit_id, 'amountCentavos', NEW.amount_centavos,
                            'method', NEW.method, 'receivedOn', NEW.received_on, 'hasInvoice', NEW.invoice_number IS NOT NULL));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_office_payment_audit() FROM PUBLIC;
                CREATE TRIGGER office_payment_audit AFTER INSERT ON komunidad.office_payments
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_office_payment_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain posted payments with a forward migration.");
    }
}
