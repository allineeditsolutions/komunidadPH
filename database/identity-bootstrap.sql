-- Existing installations of the tenancy-only slice: run once as database administrator.
-- Fresh databases already get this schema from bootstrap.sql.
CREATE SCHEMA identity AUTHORIZATION komunidad_migrator;
REVOKE ALL ON SCHEMA identity FROM PUBLIC;
GRANT USAGE ON SCHEMA identity TO komunidad_app;
