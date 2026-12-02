ALTER TABLE komunidad.invitations ENABLE ROW LEVEL SECURITY;
ALTER TABLE komunidad.invitations FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_isolation ON komunidad.invitations
    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
ALTER TABLE komunidad.privacy_acknowledgments ENABLE ROW LEVEL SECURITY;
ALTER TABLE komunidad.privacy_acknowledgments FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_isolation ON komunidad.privacy_acknowledgments
    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
GRANT SELECT, INSERT, UPDATE ON komunidad.invitations TO komunidad_app;
GRANT SELECT, INSERT ON komunidad.privacy_acknowledgments TO komunidad_app;

ALTER TABLE komunidad.invitations
    ADD CONSTRAINT fk_invitation_issuer FOREIGN KEY (issued_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT,
    ADD CONSTRAINT fk_invitation_target FOREIGN KEY (target_user_id) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT,
    ADD CONSTRAINT fk_invitation_acceptor FOREIGN KEY (accepted_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
ALTER TABLE komunidad.privacy_acknowledgments
    ADD CONSTRAINT fk_privacy_user FOREIGN KEY (user_id) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;

CREATE FUNCTION komunidad.guard_invitation_lifecycle() RETURNS trigger
LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    IF (to_jsonb(NEW) - ARRAY['accepted_at', 'accepted_by', 'revoked_at']) IS DISTINCT FROM
       (to_jsonb(OLD) - ARRAY['accepted_at', 'accepted_by', 'revoked_at']) OR
       OLD.accepted_at IS NOT NULL OR OLD.revoked_at IS NOT NULL THEN
        RAISE EXCEPTION 'Invitation grant data and completed states are immutable' USING ERRCODE = '42501';
    END IF;
    IF NEW.accepted_at IS NOT NULL AND
       (NEW.accepted_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid OR
        NEW.accepted_at < OLD.issued_at OR NEW.accepted_at >= OLD.expires_at OR
        (OLD.ends_at IS NOT NULL AND NEW.accepted_at >= OLD.ends_at)) THEN
        RAISE EXCEPTION 'Invalid invitation acceptance' USING ERRCODE = '42501';
    END IF;
    RETURN NEW;
END;
$$;
REVOKE ALL ON FUNCTION komunidad.guard_invitation_lifecycle() FROM PUBLIC;
CREATE TRIGGER invitation_lifecycle BEFORE UPDATE ON komunidad.invitations
    FOR EACH ROW EXECUTE FUNCTION komunidad.guard_invitation_lifecycle();

CREATE FUNCTION komunidad.capture_invitation_audit() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_before jsonb;
    v_after jsonb;
BEGIN
    IF TG_OP <> 'INSERT' THEN
        v_before := jsonb_build_object('role', OLD.role, 'purpose', OLD.purpose,
            'expiresAtMicros', (extract(epoch FROM OLD.expires_at) * 1000000)::bigint,
            'startsAtMicros', (extract(epoch FROM OLD.starts_at) * 1000000)::bigint,
            'endsAtMicros', (extract(epoch FROM OLD.ends_at) * 1000000)::bigint,
            'acceptedBy', OLD.accepted_by, 'acceptedAtMicros', (extract(epoch FROM OLD.accepted_at) * 1000000)::bigint,
            'revokedAtMicros', (extract(epoch FROM OLD.revoked_at) * 1000000)::bigint,
            'noticeVersion', OLD.notice_version, 'noticeHash', OLD.notice_hash);
    END IF;
    v_after := jsonb_build_object('role', NEW.role, 'purpose', NEW.purpose,
        'expiresAtMicros', (extract(epoch FROM NEW.expires_at) * 1000000)::bigint,
        'startsAtMicros', (extract(epoch FROM NEW.starts_at) * 1000000)::bigint,
        'endsAtMicros', (extract(epoch FROM NEW.ends_at) * 1000000)::bigint,
        'acceptedBy', NEW.accepted_by, 'acceptedAtMicros', (extract(epoch FROM NEW.accepted_at) * 1000000)::bigint,
        'revokedAtMicros', (extract(epoch FROM NEW.revoked_at) * 1000000)::bigint,
        'noticeVersion', NEW.notice_version, 'noticeHash', NEW.notice_hash);
    -- Recipient ciphertext/hash and token hashes are deliberately absent.
    PERFORM komunidad.append_audit(NEW.tenant_id, 'invitation.' || lower(TG_OP), 'invitation', NEW.id::text, v_before, v_after);
    RETURN NULL;
END;
$$;
REVOKE ALL ON FUNCTION komunidad.capture_invitation_audit() FROM PUBLIC;
CREATE TRIGGER invitation_audit AFTER INSERT OR UPDATE ON komunidad.invitations
    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_invitation_audit();

CREATE FUNCTION komunidad.capture_privacy_acknowledgment() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    PERFORM komunidad.append_audit(NEW.tenant_id, 'privacy.acknowledged', 'user', NEW.user_id::text, NULL,
        jsonb_build_object('noticeVersion', NEW.notice_version, 'noticeHash', NEW.notice_hash,
            'acceptedAtMicros', (extract(epoch FROM NEW.accepted_at) * 1000000)::bigint));
    RETURN NULL;
END;
$$;
REVOKE ALL ON FUNCTION komunidad.capture_privacy_acknowledgment() FROM PUBLIC;
CREATE TRIGGER privacy_acknowledgment_audit AFTER INSERT ON komunidad.privacy_acknowledgments
    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_privacy_acknowledgment();
CREATE TRIGGER privacy_acknowledgment_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.privacy_acknowledgments
    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

CREATE OR REPLACE FUNCTION komunidad.capture_membership_audit() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_before jsonb;
    v_after jsonb;
BEGIN
    IF TG_OP <> 'INSERT' THEN
        v_before := jsonb_build_object('role', OLD.role, 'isRevoked', OLD.is_revoked, 'reason', OLD.change_reason,
            'startsAtMicros', (extract(epoch FROM OLD.starts_at) * 1000000)::bigint,
            'endsAtMicros', (extract(epoch FROM OLD.ends_at) * 1000000)::bigint);
    END IF;
    IF TG_OP <> 'DELETE' THEN
        v_after := jsonb_build_object('role', NEW.role, 'isRevoked', NEW.is_revoked, 'reason', NEW.change_reason,
            'startsAtMicros', (extract(epoch FROM NEW.starts_at) * 1000000)::bigint,
            'endsAtMicros', (extract(epoch FROM NEW.ends_at) * 1000000)::bigint);
    END IF;
    PERFORM komunidad.append_audit(CASE WHEN TG_OP = 'DELETE' THEN OLD.tenant_id ELSE NEW.tenant_id END,
        'membership.' || lower(TG_OP), 'membership',
        (CASE WHEN TG_OP = 'DELETE' THEN OLD.user_id ELSE NEW.user_id END)::text, v_before, v_after);
    RETURN NULL;
END;
$$;
