# Audit trail

PostgreSQL triggers now capture association and membership INSERT, UPDATE, and DELETE operations, including raw SQL. The business change, audit event, and chain head commit or roll back together. Coverage begins when the AuditTrail migration is applied; earlier history is not reconstructed.

## Apply migrations

Use `KOMUNIDAD_MIGRATOR_CONNECTION` and apply both contexts in order:

```powershell
dotnet ef database update --project src/Komunidad.Infrastructure --context IdentityStoreDbContext
dotnet ef database update --project src/Komunidad.Infrastructure --context KomunidadDbContext
```

No additional extension or schema bootstrap is needed after the identity slice. Function SQL is embedded in the Infrastructure assembly. Audit schema downgrades are blocked to retain history; use a reviewed forward migration or a verified restore plan.

## Permissions and privacy

The runtime role can SELECT its tenant's events and head but has no INSERT, UPDATE, DELETE, or TRUNCATE privilege. Only internal trigger functions append business events. A separate narrow function records granted association access. Both tenant tables have forced RLS and EF query filters. Statement guards also reject audit history UPDATE, DELETE, and TRUNCATE by the table owner unless a privileged operator explicitly disables the guard.

Envelopes contain a version, tenant ID, sequence, actor ID, server-generated request ID, UTC epoch microseconds, action, entity type/ID, and before/after snapshots. System jobs and explicit seeding may have null actor/request IDs. API actors come from authenticated cookies, not request headers.

Snapshot fields are allowlisted: association names are `[redacted]`; membership snapshots contain role, term timestamps, and revocation state. User IDs are pseudonymous identifiers. Passwords, authenticator keys, usernames, contacts, raw IP addresses, user-agent strings, and request bodies are not collected. Future modules need their own reviewed snapshot projections and isolation tests.

Accepted tenant requests append `tenant.access_granted` before the protected endpoint runs. These show which association an actor enters, including transitions between associations, but do not assert that a previous selection was persisted or that the endpoint ultimately succeeded.

## Hash chains

Each association has its own sequence starting at 1. Its head row is locked until transaction completion, serializing concurrent appends within that association. Rolled-back events consume no sequence numbers.

Version 1 stores the exact PostgreSQL `jsonb::text` envelope as its canonical payload. Hash the UTF-8 bytes of `previousHash + payload` with SHA-256 and encode lowercase hexadecimal. The genesis hash is 64 zero characters. Never parse and reserialize payload JSON before verifying it.

The tenant verifier independently computes hashes in C#, checks envelope tenant/sequence/version, enforces contiguous sequences, and compares the final record against the head. A repeatable-read snapshot prevents concurrent appends from causing false mismatches. It detects changed payloads, broken links, missing records, and tail deletion when the head disagrees.

A privileged administrator who rewrites the entire history and its head can defeat verification against that database alone. A checkpoint retained in a separately administered database lets the worker detect rewrites or loss of previously verified history. See [external audit checkpoints](#external-audit-checkpoints).

## Read API

GET `/api/v1/associations/{tenantId}/audit-events?after=0&limit=50` requires `audit.read`, current membership, and completed officer MFA. Current defaults grant this to Association Admin and Audit Committee. Owners and unassigned users receive 403. No audit mutation endpoint exists.

Responses contain `items`, `nextCursor`, and `through`. Each item includes sequence, parsed redacted envelope, previous hash, hash, and the exact `canonicalPayload` string for independent verification. Hash that string, not a serialization of the parsed envelope. Follow `nextCursor` as `after` while preserving the initial `through` value. This fixed upper sequence makes pagination finite even though authorized reads create additional access events. Omit `through` to refresh. Page size is 1 to 100; cursors are nonnegative and `through` cannot precede `after`.

## Private security history

Global security events live in `identity.security_events`, separate from tenant history. They cover password successes/failures, MFA challenge/verification/enrollment/setup failures, logout, CSRF rejection, rate limits, and denied tenant access. Only an allowlisted action and optional actor/candidate-tenant/request IDs are accepted. The runtime role has no SELECT or DML privileges on this history.

Security events have their own serialized hash chain and immutable guard. Authentication endpoint transactions include Identity's lockout/key changes and security recording. Audit failure rolls back those changes and does not return a usable newly issued session cookie. CSRF, rate-limit, and access-denied records commit independently before business work begins. The checkpoint function returns validity, sequence and hash metadata, and the location of any break. Security payloads stay private.

## Worker verification

Set the runtime connection with `ConnectionStrings__Komunidad`. For a one-shot check:

```powershell
dotnet run --project src/Komunidad.Worker -- --verify-audit <tenant-uuid>
```

The command checks that tenant and the security chain, including existing external checkpoints when configured. Exit 0 means both verified, 1 signals corruption or invalid arguments, and 2 signals an operational error. The command does not publish new checkpoints. An empty chain without an earlier checkpoint verifies as empty.

### Daily checks

Apply the application migrations with the migrator role. Provision a dedicated PostgreSQL database for Hangfire with a separate, non-superuser login that owns that database. Set `ConnectionStrings__AuditScheduler` to that login's connection string and `ConnectionStrings__Komunidad` to the restricted application runtime connection. Keep both values in the deployment secret store. Initialize or upgrade Hangfire storage explicitly before starting the worker.

```powershell
dotnet run --project src/Komunidad.Worker -- --prepare-audit-scheduler
```

Start the worker normally to register the daily job at 00:00 UTC. By default each run reads the current association UUIDs and checks those associations plus the global security chain. The global check runs even when the association directory is empty. Hangfire persists the schedule and queue and enqueues a catch-up run after missed schedule times. The worker stays idle when neither scheduler storage nor a target list is configured.

The discovery migration backfills existing associations and registers new UUIDs in the same database transaction as association creation. The runtime role can read UUIDs from the directory. Association records and audit payloads still use tenant-scoped queries. Existing `Audit__TenantIds__0`, `Audit__TenantIds__1`, and other indexed entries remain an explicit override for deployments that intentionally verify only a subset. Remove all entries on every worker replica and in the monitoring job to enable automatic discovery.

Queue an initial run after provisioning or request a rerun without changing the daily schedule.

```powershell
dotnet run --project src/Komunidad.Worker -- --queue-audit
```

Each completed check records its outcome and completion time in `komunidad.audit_verification_runs`. Association checks also record the event count and any invalid sequence. The runtime role can insert and read these records. Corruption logs at Critical. Infrastructure errors log the error type and trigger up to two Hangfire retries of the batch. Retries can add further check records.

### External audit checkpoints

Apply the application migrations. Provision a dedicated PostgreSQL database for this deployment, administered and backed up separately from the application database. Run [audit-checkpoints.sql](../database/audit-checkpoints.sql) with an administrator that can create the checkpoint login and own the schema, then set the login password out of band. The checkpoint worker role can read and append entries. Keep administrative credentials and checkpoint backups separate from application database access and restores.

Set `ConnectionStrings__AuditCheckpoints` to the checkpoint worker connection and `Audit__RequireCheckpoints=true` for scheduled verification, one-shot checks, and monitoring. With the flag set, a missing connection setting is an error. Existing deployments can continue with database-only verification until an independent checkpoint database is provisioned.

A successful scheduled or queued run appends the verified sequence and hash for each chain when it first checks the chain or finds a later head. A same-sequence retry keeps the existing checkpoint. The worker verifies the full chain and compares the saved hash at the saved sequence before it advances the checkpoint. A shorter chain or differing hash is invalid. Automatic discovery also includes associations retained in checkpoint storage, so a restore that loses an association row still checks its earlier chain. Existing explicit UUID lists continue to limit the scope of checks.

Queue a run to establish the first baseline. Its anchors cover the history present at that run. After a restore, use the same independently retained checkpoint database and run one-shot verification or queue the daily check. An unavailable checkpoint database is an operational failure. Investigate a mismatch before advancing any checkpoint. Global security verification relies on the database-owned verification function, whose definition should be controlled alongside application migrations.

### Monitoring and alerts

Run the status command from an independent monitoring process every 15 minutes. Set `ConnectionStrings__Komunidad` and use the same checkpoint and target settings as the worker. The monitor does not need `ConnectionStrings__AuditScheduler`.

```powershell
dotnet run --project src/Komunidad.Worker -- --audit-status
```

| Exit code | Meaning |
| --- | --- |
| `0` | Each target has a successful check within 26 hours. |
| `1` | `missing` means no outcome has been recorded, `stale` means the last success is older than 26 hours, `invalid` means the chain failed verification, and `error` means the latest check could not complete. |
| `2` | Configuration or database errors prevented the status check. |

Configure the [audit alert webhook and receiver routing](audit-alerting.md) for status heartbeats, missed runs, and immediate integrity failures. A newly provisioned association reports `missing` until its first check finishes. When an alert fires, use the reported target and finish time to inspect worker and scheduler logs, then run a one-shot check for the affected association.

## Validation

Integration tests cover raw SQL, redaction and attribution, rollback, audit-write failure, RLS and privileges, owner guards, privileged corruption, tail deletion, concurrent appends, private security history, reader permissions, stable pagination, failed sign-in cookie handling, and invitation and notice evidence. Process tests exercise one-shot verification, durable job execution across worker restarts, and the monitoring command.

The [backup and restore drill](backup-restore.md) verifies real PostgreSQL archives against independently retained checkpoints.
