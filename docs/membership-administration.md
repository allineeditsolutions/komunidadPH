# Invitations and membership administration

The API supports audited invitations, account enrollment, privacy notice acknowledgment, membership listing, and membership revocation. An operator command creates a new association and issues its first administrator invitation.

## Onboarding screens

Build the React client from the repository root before running or publishing the API:

```powershell
npm --prefix src/web/onboarding ci
npm --prefix src/web/onboarding run build
dotnet run --project src/Komunidad.Api --launch-profile https
```

The build writes the static assets under the API web root. Open `/onboarding/?association=<association-uuid>` on the API's HTTPS origin. Sign in with an account that has `users.manage` and complete MFA. The screen supports listing and revoking invitations, issuing a private link, or submitting email. A recipient can open an invitation link, review the notice, create an account or sign into an existing one, and enroll an authenticator when their role requires it.

The browser test runs against locally served static assets with simulated API responses. Build both projects, then run `npm --prefix src/web/onboarding run test:browser` with Microsoft Edge installed, or set `KOMUNIDAD_BROWSER_PATH` to a Chromium executable. PostgreSQL tests exercise the actual endpoints with a captured mail transport.

## Email relay

Configure `InvitationEmail__PublicOrigin` as the public HTTPS origin serving the onboarding screens. Set `InvitationEmail__Host` and `InvitationEmail__From` for your SMTP relay. `InvitationEmail__Port` defaults to 587. For relays requiring authentication, supply `InvitationEmail__Username` and `InvitationEmail__Password` through deployment secrets. The relay must support STARTTLS. [SMTP transport documentation](https://learn.microsoft.com/en-us/dotnet/api/system.net.mail.smtpclient.enablessl)

The administrator supplies the delivery address and should verify it belongs to the intended recipient. The email provides the account username and a link whose token is in the URL fragment. The browser removes the fragment and holds the token in memory for acceptance.

The API commits the invitation before submitting mail. A successful response confirms relay submission. If submission cannot be confirmed, the screen displays a private link for manual delivery. A replacement invitation invalidates the previous token. The current workflow uses a single immediate submission attempt. Operators still deliver first-administrator command invitations manually.

## Setup

Apply the existing migration sequence with the migrator connection:

```powershell
dotnet ef database update --project src/Komunidad.Infrastructure --context IdentityStoreDbContext
dotnet ef database update --project src/Komunidad.Infrastructure --context KomunidadDbContext
```

The new migration adds invitations, append-only privacy acknowledgments, membership cursor sequences, and audit projections. It enables forced RLS and explicit runtime privileges. Its downgrade is blocked to preserve enrollment evidence. No additional database role or extension is needed.

Configure an approved privacy notice through `Privacy__NoticeVersion` and `Privacy__NoticeText`. No production notice text is supplied or invented by the application. GET `/api/v1/privacy-notice` returns its version, text, and SHA-256 hash. Issuing or accepting invitations returns 503 if the notice is unavailable. Change the version whenever the text changes; outstanding invitations are bound to both the original version and hash.

Run the API with HTTPS, the runtime connection, and a persistent protected Data Protection key ring as described in `authentication.md`. The key ring protects invitation recipient names as well as MFA secrets. Administrator-issued invitations require an active membership and completed MFA.

## First administrator

From an operator shell, configure the same runtime database, approved privacy notice, and Data Protection key ring as the API. Generate and retain an association UUID, then run:

```powershell
dotnet run --project src/Komunidad.Api --no-launch-profile -- bootstrap-association <association-uuid> "<association name>" Hoa <recipient-username> <term-end-UTC>
```

Use `Hoa` or `Condominium` and give the administrator term end as UTC in `yyyy-MM-ddTHH:mm:ssZ` format. The command returns JSON containing the association ID, invitation ID, token, and expiry. Treat that output as a credential and transfer it through the intended onboarding channel. The invitation expires after 48 hours or at the end of the administrator's term, whichever comes first.

Use the public onboarding origin and the command output to form the first administrator's link:

```text
https://<public-host>/onboarding/#tenant=<tenantId>&invite=<id>&token=<token>
```

The recipient opens the link, then signs in and enrolls in MFA before managing the association. If the token is lost, expired, or tied to an outdated privacy notice, rerun the command with the same association UUID, name, and type to replace the pending invitation. This reissue path closes once an administrator has enrolled and applies only to associations created by this command. Association creation and invitation issuance share one transaction and appear in the association audit history.

## Administration endpoints

These routes are under `/api/v1/associations/{tenantId}` and require `users.manage`, an active membership, and completed MFA:

| Method and suffix | Behavior |
| --- | --- |
| POST `/invitations` | Issue an invitation and return its token once |
| POST `/invitations/email` | Issue an invitation and submit it to the configured relay |
| GET `/invitations?after=0&limit=50` | List recipient account names, roles, terms, expiry, and status; no token/hash returned |
| POST `/invitations/{invitationId}/revoke` | Cancel an unaccepted invitation; retain history |
| GET `/memberships?after=0&limit=50` | List user IDs, roles, terms, and revocation state |
| POST `/memberships/{userId}/{role}/revoke` | Revoke a role with an allowed reason code |

List responses have `items` and `nextCursor`. Use the latter as `after`. Limits are 1 to 100. Sequences are stable cursor keys, not counts, and may have gaps.

The create request includes `username`, `role`, optional `startsAt`, `endsAt`, optional `expiresAt`, and `purpose`. Account names are opaque ASCII handles of 3 to 64 letters/digits/dots/underscores/hyphens; email addresses are not supported by this flow. Roles use the exact names from the AssociationRole enum. Purposes are `onboarding`, `officer_turnover`, or `role_change`.

Access starts now unless specified. Officer roles require a finite end after the start. Invitation expiry defaults to 48 hours, shortened to a sooner access end, and cannot exceed seven days. Acceptance stops at either invitation expiry or access end. Creating a replacement invitation for the same recipient/role cancels the previous pending token atomically.

The database stores only the SHA-256 hash of the 256-bit random token. The manual creation response and an unconfirmed email response return the token for sharing through the intended onboarding channel. Successful email submission returns the invitation identifiers and expiry. For email, send an object containing `email` and the usual create request under `invitation`.

## Role boundaries

Association Admin can assign supported association roles, including a finite Authorized Representative membership. Property Manager and Developer Representative can manage invitations and revocations for Owner, Resident, and Guard. Support and Vendor use separate grant workflows.

Authority is checked again inside each mutation transaction after locking the association row. This prevents two concurrent administrators from revoking each other and leaving no active administrator. The last active Association Admin cannot be revoked. Self-invitations and self-revocation are blocked. Pending administrator invitations do not count as active administrators; overlapping terms still need to be arranged before natural expiry.

Revocation reasons are `access_revoked`, `officer_turnover`, or `role_change`. Do not submit free-form personal details. Changes are audited, and revoked access stops on the next request. A role change uses revocation plus a new invitation, preserving the prior grant in history. Accepting an invitation may renew an expired/revoked same-role membership; it does not silently overwrite an active or planned grant.

## Acceptance

POST `/api/v1/invitations/accept` accepts `tenantId`, `invitationId`, `token`, `username`, optional `password`, and `privacyNoticeVersion`. It requires the standard antiforgery token and uses the authentication rate limit. The receiving client must display the current notice and explicitly submit its version when the person acknowledges it.

A new account can be created only by an anonymous recipient holding a valid invitation and supplying a password that meets Identity policy. If the account already exists, its actual holder must sign in first; knowing the invitation cannot replace its password or take over the account. Invitations for existing accounts also bind their user IDs. Acceptance does not issue a session cookie; new users sign in afterward. New officers must complete MFA before association access.

Recipient mismatch, bad token, expiry, cancellation, replay, and loss of the issuer's grant authority prevent acceptance. A changed notice requires a fresh invitation. No account is created on those failures.

Identity and tenant contexts share one PostgreSQL connection and transaction during acceptance. Account creation, membership grant/renewal, notice proof, invitation consumption, and audit records commit together. Concurrent acceptance has one winner. Failures roll everything back, including a newly created account.

## Officer handover

Apply the `KomunidadDbContext` migrations and build the updated onboarding client. In the association workspace, select **Officer turnover**. An Association Admin with MFA can choose an outgoing officer, an active member as successor, and the successor's term end. The successor must already have an authenticator enrolled. The roster uses member UUIDs, so confirm both IDs before scheduling.

Review the handover before confirming. The successor's term starts at the outgoing officer's existing term end. The schedule records both terms and the participants in the association audit trail. Access changes at the recorded time through the membership checks on each request. The schedule and the future membership commit together.

You can cancel through **Handover history** before the effective time. Cancellation revokes the scheduled grant and leaves the outgoing term in place. To revoke a role involved in a pending handover early, cancel that handover first. Schedule any replacement before the outgoing term expires. The UI's **Effective** status means the term boundary passed. The successor still needs a valid MFA session and must satisfy the association's access policies. Handover history shows the scheduled and cancelled events. The clock boundary itself requires no worker or extra write.

Under `/api/v1/associations/{tenantId}`, use POST `/officer-turnovers/preview` with the outgoing and successor user IDs, role, and successor term end. To schedule, POST the same fields to `/officer-turnovers` with `expectedEffectiveAt` copied from the reviewed plan. GET `/officer-turnovers` lists the history, and POST `/officer-turnovers/{id}/cancel` cancels a pending handover. Mutations require the usual antiforgery token.

## Unit access

Apply the `KomunidadDbContext` migrations and build the updated onboarding client. In the association workspace, choose **Units** to create a unit code and manage its grants. Unit codes are unique within an association. A member needs an active Owner, Resident, or Authorized Representative membership before an administrator can give them access to a unit.

The grant opens the unit profile through the API while both the grant and matching membership are active. Residents and representatives need an explicit access end time within the membership term. Owners without a grant end time inherit any membership end time. Revoking a grant takes effect on the next request. Revocation or a term change to the matching membership also revokes its grants. Renewing that membership requires new grants.

Association Admins can assign all three grant roles. Property Managers and Developer Representatives can assign Owner and Resident grants. Administrators must complete MFA. Grant issuance and revocation appear in the tenant audit trail.

The member API lists only assigned units and returns the same 404 for unknown and inaccessible units. The property and occupancy endpoints require association management access. Member portal screens, owner-managed delegation, and financial permissions are separate work.

### Property and billing contacts

In **Units and members**, open a unit to assign a block or floor and record its area. HOA locations use phases and blocks, with support for associations that do not use phases. Condo locations use a building or tower and floors. Existing unit records can be assigned locations later.

Record the owner, co-owners, tenants, or household members as dated terms. People can be individuals or corporate entities. Each unit has at most one owner term for a given date, with additional owners recorded as co-owners. The owner receives bills by default. An administrator can designate a specific current tenant and billing returns to the current owner when that tenant’s term ends. Dates use Philippine time. The end date is the first day the term is inactive.

Occupancy and bill-to records do not grant portal or financial access. Manage portal access using the separate **Member access grants** section. The audit trail records changes by record ID and omits occupant names.

In **Billing inputs and spaces**, record an optional dues class and a positive share weight with up to four decimal places. Unit area comes from **Property details**. Add parking, storage, or other spaces with a code unique to the unit, an optional area, and a rate class. Use the active setting to mark whether a space is available for billing. The audit log records updates to the inputs and spaces.

### Import opening balances

In **Units and members**, choose **Import opening balances from Excel**, or open **Opening balances** from the treasurer menu. Download the template, enter the association's existing unit codes and opening amounts in PHP, and use the day before go-live as the balance date. Fill both columns using literal values. Enter a negative amount for a credit and zero for a settled unit. Each workbook supports one worksheet, up to 1,000 rows and 2 MB.

**Validate and stage** reports row numbers for errors. Correct the workbook and upload again if any row fails. A valid upload stages the entire batch and shows the number of rows and the net total. A treasurer reviews every unit and either signs off to post its opening entry or flags it with a reason. Flagged records stay in history and the unit can be included in a corrected upload. Each unit can have one posted opening entry.

### Import units and occupants

Open **Units and members → Import units and occupants from Excel** and download the two-sheet template. Keep both sheets and their headers. Each sheet supports up to 1,000 data rows in a workbook up to 2 MB.

- **Units** adds new unit codes. Area and location are optional. Use the full path of an existing block or floor, such as `Phase P1 / Block B4`.
- **Occupants** accepts unit codes from the workbook or the directory. Use `Individual` or `Corporate` and a relationship of `Owner`, `CoOwner`, `Tenant`, or `Household`. Use YYYY-MM-DD text for dates. A tenant needs an end date, which is exclusive. Repeat a person reference within the workbook to link rows for the same person.

**Validate workbook** shows row errors or the number of new records. **Confirm import** revalidates the reviewed workbook and saves it in one transaction. Re-uploading the same file retrieves the existing receipt. The association audit log records the workbook hash and counts.

Under `/api/v1/associations/{tenantId}`, GET `/units` lists accessible units and GET `/units/{unitId}` reads one profile. Administrators can POST `/units` with `code`, GET or POST `/units/{unitId}/grants`, and POST `/units/{unitId}/grants/{grantId}/revoke`. Grant creation takes `userId`, `role`, and `endsAt`. Lists accept `after` and `limit`. Mutations require the usual antiforgery token.

## Retained evidence and privacy

Recipient names are encrypted with Data Protection; normalized name hashes bind recipients without placing names in audit history. Invitation tokens and recipient ciphertext/hash are excluded from audit projections. Grant terms, state changes, purpose, notice version/hash, and actor IDs are recorded. Membership grants from invitations use the `invitation_accepted` reason.

Notice acknowledgments record the association, user, exact notice version and hash, and server acceptance time. They are append-only and separate from optional marketing consent.

## Acknowledgment at association entry

Set `Privacy__RequireAcknowledgment=true` on the API to require acknowledgment before members can enter an association. The setting defaults to false so operators can coordinate rollout with their client. Invitation acceptance already records acknowledgment for that association and notice.

When an association request returns 403 with `privacy.acknowledgment_required`, fetch and display the current text from GET `/api/v1/privacy-notice`. After the member confirms, POST the returned `version` and `hash` as JSON to `/api/v1/associations/{tenantId}/privacy-notice/acknowledge` with the usual antiforgery token. The endpoint requires a current membership and completed MFA for officers. A 204 response lets the client retry the original request. Repeated acknowledgment preserves the original record and timestamp.

Publish a fresh version whenever the text changes. A stale submission returns 409 with `privacy.notice_changed` so the client can fetch and display the new text. Existing history stays intact. If enforcement is enabled and the notice is unavailable, protected association requests return 503.

## Verification

The solution builds with zero warnings/errors, and all 58 integration tests pass against PostgreSQL 18.3. Coverage includes new/existing account enrollment, recipient binding, replay/expiry/cancellation/replacement, wrong tenant/token/notice, revoked issuers, role escalation, last-administrator races, MFA enforcement, cursor lists, ciphertext/hash storage, redacted audit evidence, direct RLS/immutability, and late transactional failure.
