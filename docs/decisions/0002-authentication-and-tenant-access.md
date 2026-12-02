# 2 Authentication and tenant access

Status: Accepted

## Decision

Use ASP.NET Core Identity for password hashing, lockout, authenticator verification, security stamps, and session issuance. Expose a small cookie-only BFF API instead of the general Identity API's bearer-token and public-registration routes.

Global credential tables live in the private `identity` schema with a separate DbContext and migration history. Tenant-owned memberships live in `komunidad`, with forced RLS and a foreign key to the global user ID. Credentials are not association records; association permissions must never be inferred from global Identity roles or user-controlled claims.

Tenant resolution is a two-step operation. A candidate tenant scope is used exclusively to find active memberships for the authenticated user. Only successful MFA and permission checks publish a request scope for business queries. Route UUIDs allow explicit association switching on shared hosts. A configured association subdomain restricts the route UUID to its mapped association and uses the same authorization checks.

Check membership validity and revocation on every request. Require finite officer terms and MFA, including for payment-handling Admin Staff. Derive role defaults from the domain and resolve editable read mappings from approved association setting versions on each request. Use the subset of effective granting roles to match assigned-unit grants.

## Consequences

Authentication requires HTTPS even locally. Stamp validation adds an identity read per authenticated request; membership validation adds a small indexed query per association request. This is an intentional tradeoff for immediate revocation. Stamp refresh must preserve the trusted MFA claim while avoiding cookie renewal beyond the absolute session expiry.

Authenticator keys use a protected store, so production requires a backed-up, protected Data Protection key ring shared by API replicas. Public registration, credential recovery, invitations, audited role changes, and unit-level grants remain separate workflows. The current endpoints do not claim those capabilities.
