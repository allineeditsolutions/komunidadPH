# 4 Invitations and membership administration

Status: Accepted

## Decision

Use expiring, single-use, recipient-bound capabilities rather than unrestricted public registration. Keep only token hashes, encrypt recipient names, bind existing account IDs, and require an existing account's authenticated holder to accept its invitation. Do not reset credentials through invitations or sign users in automatically after acceptance.

Share one connection and transaction across the global Identity context and a candidate tenant context during acceptance. This commits account creation, grant/renewal, immutable notice acknowledgment, token consumption, and audit together. Recheck issuer authority at acceptance, rather than treating a previously issued capability as indefinite administrative authority.

Serialize administration on the association row and recheck live actor permissions after taking that lock. Protect the last active administrator and block self-changes. Keep delegation narrower for property managers/developer representatives until audited configurable permissions are available.

## Consequences

First-association provisioning and notification delivery remain explicit follow-up work. Operators configure an approved notice; invites bind its version/hash and cannot silently accept changed terms. Existing accounts require a sign-in, and officer enrollment still requires MFA before association access. Privacy proof and enrollment history are retained rather than removed by ordinary administration or schema downgrade.
