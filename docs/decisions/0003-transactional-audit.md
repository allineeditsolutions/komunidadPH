# 3 Transactional audit

Status: Accepted

## Decision

Capture tenant mutations with PostgreSQL AFTER triggers. A SaveChanges interceptor alone would miss raw SQL. Functions use a fixed search path, fully qualified objects, revoked public execution, and explicit runtime grants.

Serialize appends using each tenant's head row so mutations and audit records share a transaction and rollback boundary. Preserve canonical envelope bytes and independently verify tenant chains in C#. Keep global security history private, with an allowlisted write function and checkpoint verification limited to validity and chain metadata.

Enclose authentication mutations and security recording in one Identity transaction, and do not expose a new session cookie if it fails. Record granted association access before protected reads. Bound audit pagination by an upper sequence to avoid reads extending their own current result set.

## Consequences

Current association and membership writes now lock their tenant's head and append redacted snapshots. Future tables need explicit capture functions and tests. Retained history excludes names/contact details and secrets. Pre-migration history is not backfilled.

Database guards prevent ordinary audit rewrites. The worker can compare both chains against verified sequence and hash pairs in an independently administered checkpoint database. Schema downgrades are blocked to retain history. Worker verification supports one-shot commands and daily Hangfire checks. Automatic discovery includes UUIDs from the application directory and previously checkpointed chains. Tenant data stays behind row-level security, and the application database retains run outcomes.
