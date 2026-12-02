-- Version 1 envelopes are canonical PostgreSQL jsonb text. Hash the stored UTF-8
-- bytes verbatim; never reserialize an envelope during verification.
ALTER TABLE komunidad.audit_events ENABLE ROW LEVEL SECURITY;
ALTER TABLE komunidad.audit_events FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_isolation ON komunidad.audit_events
    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
ALTER TABLE komunidad.audit_heads ENABLE ROW LEVEL SECURITY;
ALTER TABLE komunidad.audit_heads FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_isolation ON komunidad.audit_heads
    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
GRANT SELECT ON komunidad.audit_events, komunidad.audit_heads TO komunidad_app;

CREATE TABLE identity.security_events (
    sequence bigint PRIMARY KEY,
    payload text NOT NULL,
    previous_hash varchar(64) NOT NULL,
    hash varchar(64) NOT NULL
);
CREATE TABLE identity.security_head (
    singleton boolean PRIMARY KEY CHECK (singleton),
    sequence bigint NOT NULL,
    hash varchar(64) NOT NULL
);
INSERT INTO identity.security_head VALUES (true, 0, repeat('0', 64));
-- No runtime SELECT or DML privileges on the private global security history.

CREATE FUNCTION komunidad.audit_immutable() RETURNS trigger
LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    RAISE EXCEPTION 'Audit history is append-only' USING ERRCODE = '42501';
END;
$$;
REVOKE ALL ON FUNCTION komunidad.audit_immutable() FROM PUBLIC;
CREATE TRIGGER audit_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.audit_events
    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();
CREATE TRIGGER security_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON identity.security_events
    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

-- Internal entry point. Runtime callers cannot forge business mutation events.
CREATE FUNCTION komunidad.append_audit(
    p_tenant uuid, p_action text, p_entity text, p_entity_id text, p_before jsonb, p_after jsonb)
RETURNS void LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_sequence bigint;
    v_previous text;
    v_payload text;
    v_hash text;
BEGIN
    IF p_tenant IS NULL OR p_tenant IS DISTINCT FROM nullif(current_setting('app.tenant_id', true), '')::uuid THEN
        RAISE EXCEPTION 'Missing or mismatched audit tenant' USING ERRCODE = '42501';
    END IF;
    INSERT INTO komunidad.audit_heads (tenant_id, sequence, hash)
        VALUES (p_tenant, 0, repeat('0', 64)) ON CONFLICT DO NOTHING;
    SELECT sequence + 1, hash INTO STRICT v_sequence, v_previous
        FROM komunidad.audit_heads WHERE tenant_id = p_tenant FOR UPDATE;
    v_payload := jsonb_build_object(
        'version', 1, 'tenantId', p_tenant, 'sequence', v_sequence,
        'actorId', nullif(current_setting('app.actor_id', true), '')::uuid,
        'requestId', nullif(current_setting('app.request_id', true), '')::uuid,
        'occurredAtMicros', (extract(epoch FROM clock_timestamp()) * 1000000)::bigint,
        'action', p_action, 'entity', p_entity, 'entityId', p_entity_id,
        'before', p_before, 'after', p_after)::text;
    v_hash := encode(sha256(convert_to(v_previous || v_payload, 'UTF8')), 'hex');
    INSERT INTO komunidad.audit_events (tenant_id, sequence, payload, previous_hash, hash)
        VALUES (p_tenant, v_sequence, v_payload, v_previous, v_hash);
    UPDATE komunidad.audit_heads SET sequence = v_sequence, hash = v_hash WHERE tenant_id = p_tenant;
END;
$$;
REVOKE ALL ON FUNCTION komunidad.append_audit(uuid, text, text, text, jsonb, jsonb) FROM PUBLIC;

CREATE FUNCTION komunidad.capture_association_audit() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_before jsonb;
    v_after jsonb;
BEGIN
    IF TG_OP <> 'INSERT' THEN
        v_before := jsonb_build_object('name', '[redacted]', 'associationType', OLD.association_type);
    END IF;
    IF TG_OP <> 'DELETE' THEN
        v_after := jsonb_build_object('name', '[redacted]', 'associationType', NEW.association_type);
    END IF;
    PERFORM komunidad.append_audit(CASE WHEN TG_OP = 'DELETE' THEN OLD.tenant_id ELSE NEW.tenant_id END,
        'association.' || lower(TG_OP), 'association',
        (CASE WHEN TG_OP = 'DELETE' THEN OLD.tenant_id ELSE NEW.tenant_id END)::text, v_before, v_after);
    RETURN NULL;
END;
$$;
REVOKE ALL ON FUNCTION komunidad.capture_association_audit() FROM PUBLIC;
CREATE TRIGGER association_audit AFTER INSERT OR UPDATE OR DELETE ON komunidad.associations
    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_association_audit();

CREATE FUNCTION komunidad.capture_membership_audit() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_before jsonb;
    v_after jsonb;
BEGIN
    IF TG_OP <> 'INSERT' THEN
        v_before := jsonb_build_object('role', OLD.role, 'isRevoked', OLD.is_revoked,
            'startsAtMicros', (extract(epoch FROM OLD.starts_at) * 1000000)::bigint,
            'endsAtMicros', (extract(epoch FROM OLD.ends_at) * 1000000)::bigint);
    END IF;
    IF TG_OP <> 'DELETE' THEN
        v_after := jsonb_build_object('role', NEW.role, 'isRevoked', NEW.is_revoked,
            'startsAtMicros', (extract(epoch FROM NEW.starts_at) * 1000000)::bigint,
            'endsAtMicros', (extract(epoch FROM NEW.ends_at) * 1000000)::bigint);
    END IF;
    PERFORM komunidad.append_audit(CASE WHEN TG_OP = 'DELETE' THEN OLD.tenant_id ELSE NEW.tenant_id END,
        'membership.' || lower(TG_OP), 'membership',
        (CASE WHEN TG_OP = 'DELETE' THEN OLD.user_id ELSE NEW.user_id END)::text,
        v_before, v_after);
    RETURN NULL;
END;
$$;
REVOKE ALL ON FUNCTION komunidad.capture_membership_audit() FROM PUBLIC;
CREATE TRIGGER membership_audit AFTER INSERT OR UPDATE OR DELETE ON komunidad.memberships
    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_membership_audit();

-- A narrow semantic event, distinct from the trigger-only mutation entry point.
CREATE FUNCTION komunidad.record_tenant_access() RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_tenant uuid := nullif(current_setting('app.tenant_id', true), '')::uuid;
    v_actor uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
BEGIN
    IF v_tenant IS NULL OR v_actor IS NULL THEN
        RAISE EXCEPTION 'Tenant access events require an actor and tenant' USING ERRCODE = '42501';
    END IF;
    PERFORM komunidad.append_audit(v_tenant, 'tenant.access_granted', 'association', v_tenant::text, NULL, NULL);
END;
$$;
REVOKE ALL ON FUNCTION komunidad.record_tenant_access() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION komunidad.record_tenant_access() TO komunidad_app;

CREATE FUNCTION identity.record_security_event(p_action text, p_actor uuid, p_tenant uuid, p_request uuid)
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
        'auth.rate_limited', 'tenant.access_denied') THEN
        RAISE EXCEPTION 'Unsupported security event' USING ERRCODE = '22023';
    END IF;
    SELECT sequence + 1, hash INTO STRICT v_sequence, v_previous
        FROM identity.security_head WHERE singleton FOR UPDATE;
    v_payload := jsonb_build_object('version', 1, 'sequence', v_sequence,
        'action', p_action, 'actorId', p_actor, 'tenantId', p_tenant, 'requestId', p_request,
        'occurredAtMicros', (extract(epoch FROM clock_timestamp()) * 1000000)::bigint)::text;
    v_hash := encode(sha256(convert_to(v_previous || v_payload, 'UTF8')), 'hex');
    INSERT INTO identity.security_events (sequence, payload, previous_hash, hash)
        VALUES (v_sequence, v_payload, v_previous, v_hash);
    UPDATE identity.security_head SET sequence = v_sequence, hash = v_hash WHERE singleton;
END;
$$;
REVOKE ALL ON FUNCTION identity.record_security_event(text, uuid, uuid, uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION identity.record_security_event(text, uuid, uuid, uuid) TO komunidad_app;

-- Worker health result only: no global security payload is exposed to the runtime.
CREATE FUNCTION identity.verify_security_chain() RETURNS boolean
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
           (v_row.payload::jsonb ->> 'version')::integer IS DISTINCT FROM 1 THEN
            RETURN false;
        END IF;
        v_previous := v_row.hash;
        v_expected := v_expected + 1;
    END LOOP;
    SELECT sequence, hash INTO STRICT v_head FROM identity.security_head WHERE singleton;
    RETURN v_head.sequence = v_expected - 1 AND v_head.hash = v_previous;
EXCEPTION WHEN invalid_text_representation OR numeric_value_out_of_range THEN
    RETURN false;
END;
$$;
REVOKE ALL ON FUNCTION identity.verify_security_chain() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION identity.verify_security_chain() TO komunidad_app;
