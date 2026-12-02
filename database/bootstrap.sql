-- Run once as the administrator of a NEW dedicated Komunidad database.
-- Set login passwords out of band before using the roles. No default passwords.
CREATE ROLE komunidad_migrator LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS;
CREATE ROLE komunidad_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS;
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
CREATE SCHEMA komunidad AUTHORIZATION komunidad_migrator;
REVOKE ALL ON SCHEMA komunidad FROM PUBLIC;
GRANT USAGE ON SCHEMA komunidad TO komunidad_app;
CREATE SCHEMA identity AUTHORIZATION komunidad_migrator;
REVOKE ALL ON SCHEMA identity FROM PUBLIC;
GRANT USAGE ON SCHEMA identity TO komunidad_app;
-- Table privileges are granted explicitly in each reviewed migration.
