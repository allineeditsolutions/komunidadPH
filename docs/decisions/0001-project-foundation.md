# 1 Project foundation

Status: Accepted for initial scaffold

## Context

The Technical MVP Spec specifies .NET 10, React with TypeScript, PostgreSQL, a modular monolith, one API host, and a separate worker. General preferences in `skill.md` mention .NET 8 and Blazor Server. There is no existing application to migrate.

## Decision

Follow the project-specific technical spec. Separate Domain, Application, Infrastructure, Api, and Worker projects. Keep the domain independent of frameworks and persistence. Add React applications with their first user journeys.

Start with buildable boundaries and API liveness. Add EF Core/Npgsql, identity, and a durable scheduler alongside their tested behavior. Expose business endpoints only after tenant resolution and authorization are enforced.

## Consequences

The scaffold builds without a database but provides no authentication or tenant isolation. PostgreSQL RLS, query filters, cookie sessions, officer MFA, term-bound permissions, and audited writes are required before using real association data.

Money uses integer centavos. Ledger and audit records must be append-only, financial corrections must use reversals, and payment settlement must go directly to the association. Implement and test these requirements in their respective slices.
