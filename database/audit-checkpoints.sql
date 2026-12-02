-- Run once as the administrator of a separate, dedicated checkpoint database.
-- Set the role password out of band. Keep this database outside application restores.
BEGIN;
CREATE ROLE komunidad_checkpoint_worker LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS;
CREATE SCHEMA audit_checkpoint;
REVOKE ALL ON SCHEMA audit_checkpoint FROM PUBLIC;
GRANT USAGE ON SCHEMA audit_checkpoint TO komunidad_checkpoint_worker;

CREATE TABLE audit_checkpoint.anchors (
    target uuid NOT NULL,
    sequence bigint NOT NULL CHECK (sequence >= 0),
    hash text NOT NULL CHECK (hash ~ '^[0-9a-f]{64}$' AND (sequence > 0 OR hash = repeat('0', 64))),
    recorded_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (target, sequence)
);
GRANT SELECT, INSERT (target, sequence, hash) ON audit_checkpoint.anchors TO komunidad_checkpoint_worker;
COMMIT;
