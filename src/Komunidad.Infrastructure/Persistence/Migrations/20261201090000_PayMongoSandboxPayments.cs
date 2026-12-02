using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Komunidad.Infrastructure.Persistence.Migrations;

[DbContext(typeof(KomunidadDbContext))]
[Migration("20261201090000_PayMongoSandboxPayments")]
public sealed class PayMongoSandboxPayments : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE komunidad.sandbox_payment_ledger (
            tenant_id uuid NOT NULL,
            checkout_id uuid NOT NULL,
            event_id varchar(100) NOT NULL UNIQUE,
            payment_id varchar(100) NOT NULL UNIQUE,
            principal_centavos bigint NOT NULL CHECK (principal_centavos > 0),
            fee_centavos bigint NOT NULL CHECK (fee_centavos >= 0),
            recorded_at timestamptz NOT NULL DEFAULT statement_timestamp(),
            PRIMARY KEY (tenant_id, checkout_id),
            FOREIGN KEY (tenant_id, checkout_id) REFERENCES komunidad.sandbox_checkouts (tenant_id, id)
        );
        ALTER TABLE komunidad.sandbox_payment_ledger ENABLE ROW LEVEL SECURITY;
        ALTER TABLE komunidad.sandbox_payment_ledger FORCE ROW LEVEL SECURITY;
        CREATE POLICY read_own_sandbox_payment ON komunidad.sandbox_payment_ledger FOR SELECT TO komunidad_app
            USING (EXISTS (SELECT 1 FROM komunidad.sandbox_checkouts AS checkout
                WHERE checkout.tenant_id = sandbox_payment_ledger.tenant_id AND checkout.id = sandbox_payment_ledger.checkout_id));
        CREATE POLICY verify_sandbox_checkout ON komunidad.sandbox_checkouts FOR SELECT TO komunidad_migrator
            USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
        CREATE POLICY write_sandbox_payment ON komunidad.sandbox_payment_ledger TO komunidad_migrator
            USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
        GRANT SELECT ON komunidad.sandbox_payment_ledger TO komunidad_app;
        CREATE TRIGGER preserve_sandbox_payments BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.sandbox_payment_ledger
            FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

        CREATE FUNCTION komunidad.record_sandbox_payment(
            association uuid, attempt uuid, session text, event text, payment text, total bigint
        ) RETURNS text LANGUAGE plpgsql SECURITY DEFINER
            SET search_path = pg_catalog, pg_temp AS $$
        DECLARE
            quote record;
        BEGIN
            IF association IS NULL OR association IS DISTINCT FROM nullif(current_setting('app.tenant_id', true), '')::uuid
                OR nullif(current_setting('app.actor_id', true), '') IS NOT NULL THEN
                RAISE EXCEPTION 'Sandbox intake requires the association system scope' USING ERRCODE = '42501';
            END IF;
            SELECT * INTO quote FROM komunidad.sandbox_checkouts WHERE tenant_id = association AND id = attempt;
            IF NOT FOUND THEN RETURN 'Unknown'; END IF;
            IF quote.status <> 'Ready' THEN RETURN 'Pending'; END IF;
            IF quote.provider_session_id IS DISTINCT FROM session OR
                quote.amount_centavos + quote.fee_centavos IS DISTINCT FROM total THEN
                RETURN 'Mismatch';
            END IF;

            INSERT INTO komunidad.sandbox_payment_ledger
                (tenant_id, checkout_id, event_id, payment_id, principal_centavos, fee_centavos)
            VALUES (association, attempt, event, payment, quote.amount_centavos, quote.fee_centavos)
                ON CONFLICT DO NOTHING;
            IF FOUND THEN
                PERFORM komunidad.append_audit(association, 'sandbox_checkout.payment_verified', 'sandbox_checkout', attempt::text,
                    NULL, jsonb_build_object('unit_id', quote.unit_id, 'principal_centavos', quote.amount_centavos,
                    'fee_centavos', quote.fee_centavos));
                RETURN 'Recorded';
            END IF;
            IF EXISTS (SELECT 1 FROM komunidad.sandbox_payment_ledger
                WHERE tenant_id = association AND checkout_id = attempt AND payment_id = payment) THEN
                RETURN 'Recorded';
            END IF;
            RETURN 'Mismatch';
        END; $$;
        REVOKE ALL ON FUNCTION komunidad.record_sandbox_payment(uuid, uuid, text, text, text, bigint) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION komunidad.record_sandbox_payment(uuid, uuid, text, text, text, bigint) TO komunidad_app;
        """);

    protected override void Down(MigrationBuilder migrationBuilder)
        => throw new NotSupportedException("Sandbox payment ledger history is forward-only.");
}
