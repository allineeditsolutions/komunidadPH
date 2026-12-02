# KomunidadPH

KomunidadPH helps Philippine homeowners associations and condominium corporations manage billing, collections, financial transparency, and compliance. See the backlog for the product and technical scope.

This checkout contains the backend scaffold, PostgreSQL tenancy, authentication, transactional audit, and invitation-based enrollment. Secure sessions, officer MFA, first-association provisioning, membership administration, privacy notice evidence, and chain verification are implemented.

## Local setup

Install .NET SDK 10.0.401 or a later patch in the same feature band. Persistence tests require Docker or local PostgreSQL binaries. Node.js will be needed when React applications are added.

```powershell
dotnet restore KomunidadPH.sln
dotnet build KomunidadPH.sln --no-restore
dotnet run --project src/Komunidad.Api --launch-profile http
```

Open `http://localhost:5171/health/live` to check process liveness. The HTTP profile is for local development. Use `/health/ready` to check the configured PostgreSQL runtime role and required schema. See [API hosting](docs/hosting.md) for production settings and health probes.

Start the worker separately with `dotnet run --project src/Komunidad.Worker`. With PostgreSQL-backed Hangfire storage configured, it discovers associations and verifies their audit chains daily. See [audit history and worker checks](docs/audit-trail.md#worker-verification) for one-shot verification, scheduler setup, and monitoring.

## Project boundaries

| Project | Responsibility | References |
| --- | --- | --- |
| Komunidad.Domain | Entities, value objects, domain rules | None |
| Komunidad.Application | Use cases, authorization contracts, validation | Domain |
| Komunidad.Infrastructure | Persistence and external adapters | Application |
| Komunidad.Api | HTTP endpoints, middleware, composition | Application, Infrastructure |
| Komunidad.Worker | Durable jobs and composition | Application, Infrastructure |

Business rules belong outside endpoints and UI components. Domain contains the association model, Application contains immutable tenant context, and Infrastructure contains EF Core persistence and migrations.

See [PostgreSQL tenancy setup and tests](docs/postgresql-tenancy.md) and [authentication setup and protocol](docs/authentication.md). Authentication requires the configured runtime database and the HTTPS launch profile. There are no default accounts or passwords.

See [invitations and membership administration](docs/membership-administration.md) for the onboarding screens, email relay setup, manual links, and role boundaries.

See [association settings](docs/settings.md) for defaults, effective dates, two-officer approvals, and snapshots.

See [build and verification](docs/ci.md) for the GitHub Actions workflow and local checks.

See [the backlog](docs/foundation-backlog.md) and [the stack decision](docs/decisions/0001-project-foundation.md).

Open `/onboarding/` and sign in with an officer account to enter the association workspace. The dashboard and navigation list the tools available to that officer. On the shared portal, enter the association UUID. Dedicated association hosts select the association automatically.

See the [November 27 progress note](docs/progress/2026-11-27.md) for the latest milestones, verification, and next work. The [November 25 checkpoint](docs/progress/2026-11-25.md) records the foundation and initial demo.

Use synthetic development data. Keep any local credentials in `src/Komunidad.Api/secrets.json` or `src/Komunidad.Worker/secrets.json`, beside the corresponding project's `appsettings.json`. Both files are optional and are excluded from Git and publish output. Use the JSON configuration hierarchy, such as `ConnectionStrings.Komunidad`, inside the file. Environment variables and startup arguments take precedence.

Deploy credentials through the environment or your host's secret store. Keep resident data and provider credentials outside Git.
