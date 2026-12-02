using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Komunidad.Infrastructure.Persistence.Migrations;

[DbContext(typeof(KomunidadDbContext))]
[Migration("20261126013000_AuditSecurityCheckpoint")]
public sealed class AuditSecurityCheckpoint : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION identity.verify_security_checkpoint(p_sequence bigint, p_hash text)
        RETURNS TABLE (is_valid boolean, events_checked bigint, last_hash text, invalid_sequence bigint)
        LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
        DECLARE
            v_row record;
            v_expected bigint := 1;
            v_previous text := repeat('0', 64);
            v_head record;
        BEGIN
            FOR v_row IN SELECT sequence, payload, previous_hash, hash FROM identity.security_events ORDER BY sequence LOOP
                IF v_row.sequence <> v_expected OR v_row.previous_hash <> v_previous OR
                   v_row.hash <> encode(sha256(convert_to(v_previous || v_row.payload, 'UTF8')), 'hex') OR
                   (v_row.payload::jsonb ->> 'sequence')::bigint IS DISTINCT FROM v_expected OR
                   (v_row.payload::jsonb ->> 'version')::integer IS DISTINCT FROM 1 OR
                   (v_expected = p_sequence AND v_row.hash IS DISTINCT FROM p_hash) THEN
                    RETURN QUERY SELECT false, v_expected - 1, v_previous, v_expected;
                    RETURN;
                END IF;
                v_previous := v_row.hash;
                v_expected := v_expected + 1;
            END LOOP;
            SELECT sequence, hash INTO v_head FROM identity.security_head WHERE singleton;
            IF NOT FOUND OR v_head.sequence <> v_expected - 1 OR v_head.hash <> v_previous OR v_expected <= p_sequence THEN
                RETURN QUERY SELECT false, v_expected - 1, v_previous, v_expected;
            ELSE
                RETURN QUERY SELECT true, v_expected - 1, v_previous, NULL::bigint;
            END IF;
        EXCEPTION WHEN invalid_text_representation OR numeric_value_out_of_range THEN
            RETURN QUERY SELECT false, v_expected - 1, v_previous, v_expected;
        END;
        $$;
        REVOKE ALL ON FUNCTION identity.verify_security_checkpoint(bigint, text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION identity.verify_security_checkpoint(bigint, text) TO komunidad_app;

        CREATE OR REPLACE FUNCTION identity.verify_security_chain() RETURNS boolean
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
            SELECT is_valid FROM identity.verify_security_checkpoint(0, repeat('0', 64));
        $$;
        """);

    protected override void Down(MigrationBuilder migrationBuilder)
        => throw new NotSupportedException("Use a forward migration to change audit checkpoint verification.");
}
