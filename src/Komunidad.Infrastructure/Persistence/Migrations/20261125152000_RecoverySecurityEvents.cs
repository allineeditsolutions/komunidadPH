using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Komunidad.Infrastructure.Persistence.Migrations;

[DbContext(typeof(KomunidadDbContext))]
[Migration("20261125152000_RecoverySecurityEvents")]
public sealed class RecoverySecurityEvents : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION identity.record_security_event(p_action text, p_actor uuid, p_tenant uuid, p_request uuid)
        RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
        DECLARE
            v_sequence bigint;
            v_previous text;
            v_payload text;
            v_hash text;
        BEGIN
            IF p_action IS NULL OR p_action NOT IN (
                'auth.login_succeeded', 'auth.login_failed', 'auth.mfa_challenged', 'auth.mfa_failed', 'auth.mfa_verified',
                'auth.mfa_setup', 'auth.mfa_enrolled', 'auth.logout', 'auth.csrf_failed',
                'auth.rate_limited', 'tenant.access_denied',
                'recovery.password_issued', 'recovery.password_completed', 'recovery.password_rejected',
                'recovery.mfa_issued', 'recovery.mfa_completed', 'recovery.mfa_rejected') THEN
                RAISE EXCEPTION 'Unsupported security event' USING ERRCODE = '22023';
            END IF;
            SELECT sequence + 1, hash INTO STRICT v_sequence, v_previous
                FROM identity.security_head WHERE singleton FOR UPDATE;
            v_payload := jsonb_build_object('version', 1, 'sequence', v_sequence, 'action', p_action,
                'actorId', CASE WHEN p_action IN ('recovery.password_issued', 'recovery.mfa_issued') THEN NULL ELSE p_actor END,
                'subjectId', CASE WHEN p_action IN ('recovery.password_issued', 'recovery.mfa_issued',
                    'recovery.password_completed', 'recovery.mfa_completed') THEN p_actor ELSE NULL END,
                'tenantId', p_tenant, 'requestId', p_request,
                'occurredAtMicros', (extract(epoch FROM clock_timestamp()) * 1000000)::bigint)::text;
            v_hash := encode(sha256(convert_to(v_previous || v_payload, 'UTF8')), 'hex');
            INSERT INTO identity.security_events (sequence, payload, previous_hash, hash)
                VALUES (v_sequence, v_payload, v_previous, v_hash);
            UPDATE identity.security_head SET sequence = v_sequence, hash = v_hash WHERE singleton;
        END;
        $$;
        """);

    protected override void Down(MigrationBuilder migrationBuilder)
        => throw new NotSupportedException("Retain the recovery security event schema with a forward migration.");
}
