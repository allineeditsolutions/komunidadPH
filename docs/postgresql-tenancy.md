# PostgreSQL tenancy

This slice implements database isolation for association records and memberships. The API now verifies memberships before publishing a request tenant scope; see `authentication.md`. API and worker register persistence only when `ConnectionStrings:Komunidad` is configured. Background-worker scopes remain empty until a trusted job selects a tenant.

## Database setup

Use a new dedicated PostgreSQL 16 or newer database. Run `database/bootstrap.sql` as its administrator once. The script creates the `komunidad_migrator` and `komunidad_app` login roles and the migrator-owned `komunidad` schema. Roles initially have no password. Set separate strong passwords through your administrator's secret-management process; in psql, `\password komunidad_migrator` and `\password komunidad_app` prompt without putting passwords in command history. Roles are cluster-wide, so bootstrap intentionally fails if these role names already exist. Provision existing roles separately after reviewing their privileges.

Restore the local EF tool and dependencies:

```powershell
dotnet tool restore
dotnet restore KomunidadPH.sln --locked-mode
```

Set `KOMUNIDAD_MIGRATOR_CONNECTION` securely to the dedicated database using the migrator role, then apply migrations:

```powershell
dotnet ef database update --project src/Komunidad.Infrastructure --context IdentityStoreDbContext
dotnet ef database update --project src/Komunidad.Infrastructure --context KomunidadDbContext
```

The first migration creates `komunidad.associations`, enables and forces RLS, and explicitly grants only SELECT, INSERT, UPDATE, and DELETE to the runtime role. Migration history remains inaccessible to the runtime role. There are no blanket grants for future tables; each tenant table needs its own reviewed policy and privileges.

Rolling back this initial migration drops association records. Use Down only for disposable development databases. For a database containing records, export and verify a backup first and use a reviewed forward migration or a tested restore plan; do not run an automatic downgrade.

Configure API and worker through `ConnectionStrings__Komunidad` using the runtime role. Do not use the migrator or administrator connection for application processes. The hosts do not apply migrations on startup. Clear migration credentials from the application environment after migration. Keep passwords out of appsettings files and source control.

## Unit of work

Trusted application code constructs an immutable `TenantScope` only after verifying membership and resource authorization, or after loading a tenant-bound job. Neither subdomains nor request headers prove authorization. The identity slice now implements this check for association routes. Its private membership-discovery scope is not exposed to business endpoints before authorization succeeds.

Use one DbContext per tenant and begin an explicit EF transaction for both reads and writes. Its transaction interceptor sets `app.tenant_id` through a parameterized, transaction-local `set_config` call. It handles synchronous, asynchronous, and adopted transactions. Commit or rollback clears the context. EF query filters provide a second isolation layer, and SaveChanges checks both the tenant and explicit transaction.

Without tenant context, RLS returns no rows and rejects writes, including raw SQL and queries that disable EF filters. The policy treats both missing and empty settings as no tenant, which matters after a reused connection finishes a transaction. Invalid UUID context fails with a database error. RLS protects against accidental cross-tenant access; application code and database credentials remain trusted and must never be exposed to arbitrary SQL execution.

The association primary key is `tenant_id`. Future tenant-owned child tables must use tenant-first keys/indexes and composite foreign keys to prevent cross-tenant relationships. Every new tenant table requires isolation tests.

## Integration tests

With Docker running, the fixture starts a disposable PostgreSQL Testcontainer:

```powershell
dotnet build KomunidadPH.sln
dotnet test tests/Komunidad.IntegrationTests --no-build --no-restore
```

On Windows with local PostgreSQL binaries, this script initializes a fresh password-protected cluster, runs the same tests, and stops it in a finally block:

```powershell
./scripts/Test-LocalPostgres.ps1
# Optional: -PostgresBin 'C:/Program Files/PostgreSQL/18/bin' -Port 55439
```

The runner uses `KOMUNIDAD_TEST_ADMIN_CONNECTION` internally. If supplying this override manually, use only a fresh disposable cluster: the fixture creates fixed database roles and objects. Never point it at a shared or production server. An external cluster is not deleted by the fixture.

Stopped local clusters and diagnostic logs remain under ignored `.local/`. They contain generated test credentials and synthetic records; treat the folder as disposable local test state. An interrupted shell may require stopping that specific cluster with `pg_ctl -D <cluster-data-directory> -m fast -w stop`.

Verified locally against PostgreSQL 18.3: migrations applied as the non-superuser migrator and all 58 integration tests passed, including the original 15 isolation tests, HTTP authentication, audit checks, and invitation/membership administration. The Docker-backed path is provided but was not executed on this machine because Docker is unavailable.
