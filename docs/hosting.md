# API hosting

For a production deployment, apply the database migrations using the migrator role before starting the API. Use the restricted `komunidad_app` role for `ConnectionStrings__Komunidad`. See [PostgreSQL tenancy setup](postgresql-tenancy.md).

## Railpack build

Set the deployment **Root directory** to the Git repository root, where `railpack.json` and `KomunidadPH.sln` live. Let Railpack use the build and start commands in `railpack.json`. The build needs the API's sibling .NET projects and `src/web/onboarding`. Railpack builds the frontend before publishing the API and serves the published app on the platform's `PORT` (3000 by default). [.NET provider](https://railpack.com/languages/dotnet) · [Railpack configuration](https://railpack.com/config/file)

Supply the runtime settings below through the hosting platform. Configure the exact proxy peer IP and mount a persistent key directory and its encryption certificate for a database-backed production deployment.

| Environment variable | Configuration |
| --- | --- |
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `AllowedHosts` | Semicolon-delimited public hostnames, such as `portal.example.com;board.example.com`. Use exact names without schemes or ports. A production HTTP host with a database requires this list. |
| `ReverseProxy__KnownProxies__0` | IP address of the immediate reverse proxy as seen by Kestrel. Add indexed entries for additional proxy peers, if needed. Omit these entries when Kestrel handles public TLS directly. |
| `ReverseProxy__HttpsPort` | Public TLS port used for HTTP redirects when proxying. Defaults to `443`. |
| `DataProtection__KeyPath` | Absolute path to an existing, writable, persistent key directory. |
| `DataProtection__CertificatePath` | Path to a PFX containing an RSA private key to encrypt the key ring. This certificate is separate from the TLS certificate. |
| `DataProtection__CertificatePassword` | PFX password, provided by the deployment secret store if needed. |

Keep the proxied backend on a private or loopback interface. The proxy must preserve the incoming `Host` and overwrite `X-Forwarded-For` and `X-Forwarded-Proto` with the client IP and original scheme. The API accepts one matching pair from a configured proxy peer. Leave `ASPNETCORE_FORWARDEDHEADERS_ENABLED` unset.

Mount the same key ring and encryption certificate on all replicas. Restrict access to the ring and the PFX. Store recoverable backups of both, including the PFX password where applicable. Production operator commands that provision associations or issue recovery codes need the same key configuration as the API. Preserve existing keys and their decryption certificates when planning rotation. Adding a certificate encrypts newly generated keys. Existing key files retain their original protection.

## Association subdomains

Add each public hostname to DNS, TLS, the reverse proxy, and `AllowedHosts`. Then configure each dedicated hostname with its provisioned association UUID. Use the ASCII DNS form for internationalized domains.

```json
{
  "AllowedHosts": "portal.example.com;maple.example.com",
  "AssociationHosts": {
    "maple.example.com": "12345678-abcd-4321-abcd-123456789abc"
  }
}
```

Deploy the same mapping on every replica and restart the API after changing it. In this example, `maple.example.com` selects Maple in onboarding and accepts only Maple's association routes and invitations. `portal.example.com` is a shared host where users can select an association by UUID. Every protected route still checks the user's current membership, MFA, and permissions. Sign-in cookies are host-only, so switching hosts can require signing in again.

`GET /api/v1/association-context` returns the configured UUID for the current host or `204` for a shared host. The response contains no association details or account access information. For emailed invitations across several associations, set `InvitationEmail__PublicOrigin` to an allowed shared HTTPS origin. A dedicated origin can issue email links for its mapped association. Manual links use the hostname currently open in the browser.

## Health probes

| Path | Result |
| --- | --- |
| `/health/live` | Returns `200 Healthy` when the HTTP process can answer, even when PostgreSQL is unavailable. |
| `/health/ready` | Returns `200 Healthy` when the database check passes, or `503 Unhealthy` if PostgreSQL, the expected runtime role, or the required schema checks fail. |

Use the liveness path for process restart checks and the readiness path to decide whether to send traffic. Configure probes with an allowed `Host` and HTTPS, either directly or through the trusted proxy. Readiness checks selected schema objects and verifies that a query without tenant context cannot see associations.
