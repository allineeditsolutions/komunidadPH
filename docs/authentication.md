# Authentication and tenant access

## Account recovery

From the onboarding sign-in screen, choose **Recover your account**. Recovery codes are issued by a trusted platform operator after verifying the account holder through an established channel. Association administrators and the public API have no code issuance route.

Apply the current `KomunidadDbContext` migration before deploying the recovery API. With the runtime database connection configured, a verified operator can run either command:

```powershell
dotnet run --project src/Komunidad.Api --no-launch-profile -- issue-recovery password <username>
dotnet run --project src/Komunidad.Api --no-launch-profile -- issue-recovery mfa <username>
```

The command returns the code and expiration once. Share it privately with the verified account holder. Codes expire after 20 minutes, are tied to the account and recovery type, and are stored as hashes. Reissuing a code replaces the previous code for that type. Successful recovery consumes outstanding codes, revokes active sessions and pending MFA challenges, and records an event in the private security history. The issuance event records the target account ID and identifies issuance as an operator action.

Password recovery asks for a new password and preserves any existing authenticator. Authenticator recovery asks for the current password, replaces the old key, and clears the previous authenticator enrollment. Officers must enroll a new authenticator before regaining association access. If both factors are lost, complete password recovery first and have the operator issue a fresh authenticator recovery code afterward.

The API supports password sign-in, authenticator MFA, secure cookie sessions, CSRF protection, and live membership and permission checks. See `membership-administration.md` for audited invitations and enrollment.

## Apply migrations

For a fresh database, follow `postgresql-tenancy.md` and run `database/bootstrap.sql` as the database administrator. This creates both `komunidad` and `identity` schemas. For an existing database bootstrapped before the identity slice, run `database/identity-bootstrap.sql` once as administrator instead.

Set `KOMUNIDAD_MIGRATOR_CONNECTION` securely and apply both contexts in this order:

```powershell
dotnet tool restore
dotnet ef database update --project src/Komunidad.Infrastructure --context IdentityStoreDbContext
dotnet ef database update --project src/Komunidad.Infrastructure --context KomunidadDbContext
```

Identity must migrate first because memberships reference global user IDs. Both histories are private to the migrator. New migrations explicitly grant runtime table privileges. Do not roll back populated databases automatically: dropping memberships or identity tables loses access records, and identity rollback is blocked while membership foreign keys exist. Use reviewed forward migrations or a verified backup/restore plan.

Set `ConnectionStrings__Komunidad` to the **runtime** connection and start the API with `dotnet run --project src/Komunidad.Api --launch-profile https`. Authentication endpoints are mounted only when this connection is configured; liveness still works without a database. Trust the .NET development HTTPS certificate locally if needed. Secure cookies intentionally require HTTPS in development as well as production.

Account creation requires a valid invitation. Operators provision the first administrator with the command in [membership administration](membership-administration.md). Later member enrollment uses invitations issued by authorized association staff.

## Browser protocol

Use the same origin for UI and API. The client keeps cookies in the browser and never receives a bearer token.

1. GET `/api/v1/auth/csrf` and read the response's `token`. Send it in `X-CSRF-TOKEN` for every POST, including login and logout. Retain the HttpOnly antiforgery cookie. Fetch a new token after login, MFA completion, or any change in signed-in identity.
2. POST `/api/v1/auth/login` with `{ "username": "...", "password": "..." }`. HTTP 204 means signed in. HTTP 202 with `requiresMfa: true` means only a five-minute MFA challenge cookie exists; no application session has been issued.
3. For an MFA challenge, POST `/api/v1/auth/mfa/verify` with `{ "code": "123456" }`. Only a valid authenticator code issues the application session. Remembered-device and recovery-code bypasses are not exposed.
4. GET `/api/v1/auth/me` to inspect the current user ID and whether MFA was completed. POST `/api/v1/auth/logout` to remove browser sign-in cookies.

Application cookies are host-only, HttpOnly, Secure, and SameSite Strict. Tickets expire after an absolute 30 minutes without sliding renewal. Security stamps are checked every request; updating a user's stamp invalidates their existing sessions. Logout clears the current browser session; it is not an all-device revocation operation.

Authentication failures use generic responses. Five password failures lock an account for 15 minutes. Login, MFA verification, setup, and enable operations share a ten-requests-per-minute IP limit. API challenge/forbid responses use 401/403 problem details rather than browser redirects. Responses under `/api/v1` are marked non-cacheable.

## MFA enrollment

An officer without MFA can sign in to enroll. Association access requires a completed MFA session. POST `/api/v1/auth/mfa/setup` with the current password to obtain a shared key for an authenticator using the issuer `KomunidadPH`. Then POST `/api/v1/auth/mfa/enable` with a valid six-digit code. Successful enrollment issues an MFA-completed session. Use the audited recovery flow to replace an existing authenticator.

Authenticator keys are encrypted in the identity token table using ASP.NET Data Protection. A database-backed Production host requires an existing persistent `DataProtection__KeyPath` and an RSA certificate to encrypt newly generated key-ring files. Back up the key ring and its encryption certificate separately from the database. Every API replica uses the same key ring and application name. Losing keys prevents authenticator-secret decryption. See [API hosting](hosting.md) for configuration and backup details.

## Association access

GET `/api/v1/associations/{tenantId}` requires `association.read`. The settings routes have separate read, management, and approval permissions. See [association settings](settings.md) for the current catalog and approval rules.

Each request queries current, non-revoked memberships for the signed-in user, inside the candidate tenant's RLS transaction. Membership starts are inclusive and ends are exclusive. Only after authorization succeeds does middleware publish the immutable request TenantScope and allow the endpoint to resolve its tenant DbContext. On a configured association subdomain, the route UUID must match the host mapping. Shared hosts use the route UUID to select the candidate. See [association subdomains](hosting.md#association-subdomains).

All active officer/staff/support roles require a completed MFA session and a finite term. This includes Admin Staff because that role records payments and handles personal data. Current defaults grant `tenant.manage` only to Association Admin, Property Manager, and Developer Representative. Owners can read association identity, but cannot manage settings. Vendors and authorized representatives have no general association permission until their job/authorization scopes are implemented. Unknown permissions and roles grant no access.

Membership revocation and term expiry take effect on the next request, including for existing cookies. A missing tenant, missing membership, missing permission, and missing officer MFA all produce the same 403 `tenant.access_denied` response. Officer turnover notifications and handover workflows still need the administration/worker slices; request-time expiry does not depend on those jobs. Membership mutations and accepted/denied access are now audited as described in `audit-trail.md`.

Default permissions are currently code-defined. Association-configurable mappings will be introduced with the audited settings engine. See `membership-administration.md` for member management and unit access.

## Verification

Build, then run `scripts/Test-LocalPostgres.ps1` or the Docker-backed integration fixture as described in `postgresql-tenancy.md`. The same PostgreSQL fixture applies both migration sets, runs the real Identity store and HTTP middleware, and also runs the original RLS tests. Tests cover enrollment and login MFA, password-only officer denial, role denial, association switching, expiry, revocation, secure cookies, CSRF, lockout, rate limiting, security-stamp revocation, absolute session lifetime, and encrypted authenticator secrets.
