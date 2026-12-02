# Foundation backlog

The backend scaffold, PostgreSQL tenancy, authentication, transactional audit, invitations, and membership administration are implemented. Phase 0 acceptance criteria remain open.

## Delivered

- API, worker, Domain, Application, and Infrastructure projects with explicit dependency direction.
- Nullable references, warnings as errors, SDK selection, and editor defaults.
- API liveness and exception handling with problem details.
- Local setup instructions and an architecture decision.
- Association persistence with EF Core/Npgsql, reviewed initial migration, separate runtime/migrator roles, forced RLS, query filters, and transaction-local tenant context.
- PostgreSQL integration tests for missing context, cross-tenant access, pooled connections, rollback/commit cleanup, forced owner RLS, and restricted runtime privileges.
- Dependency lock files, a pinned local EF tool, and a disposable local PostgreSQL test runner.
- Cookie sessions, CSRF, password lockout, rate limiting, authenticator MFA with encrypted secrets, and immediate security-stamp checks.
- Tenant-owned memberships with RLS, finite officer terms, request-time revocation/expiry, default permission checks, and association read/settings metadata routes.
- HTTP integration tests for login/enrollment, officer MFA, access denial, expiry/revocation, security controls, and absolute ticket lifetime.
- Database-triggered association/membership audit, redacted snapshots, per-tenant hash chains, forced audit RLS, and append-only guards.
- Transactional private security history for sign-in/MFA, CSRF/rate-limit rejection, and denied access; accepted access recorded per association.
- Permission-gated audit reading, stable cursor snapshots, independent chain verification, and worker command/opt-in daily checks.
- Expiring single-use invitations, new/existing-account enrollment, privacy version/hash acknowledgments, and atomic account/grant/audit transactions.
- Tenant-scoped invitation/member lists, constrained delegation, immediate revocation, and last-administrator/self-change protection.
- Operator provisioning for new associations and their first administrator, with audited reissue before enrollment.
- Configurable notice enforcement at association entry, with audited acknowledgment of the exact version and text hash.
- Same-origin onboarding screens for invitation administration, acceptance, privacy acknowledgment, and MFA, with email relay submission and manual links.
- Audited password and authenticator recovery with operator-issued codes and session revocation.
- Officer turnover with a reviewed schedule, successor readiness checks, cancellation, and audited term changes.
- Basic unit profiles and audited unit-specific access grants for owners, residents, and authorized representatives.
- Audited settings core with typed defaults, effective dates, immutable snapshots, and approval by a second officer for sensitive changes.
- GitHub Actions workflow for dependency audits, builds, PostgreSQL tests, migration script generation, and a browser check against the published API.
- Production host allowlisting, explicit trusted-proxy configuration, certificate-encrypted Data Protection key storage, and a database readiness probe.
- Explicit association subdomain mappings, onboarding without UUID entry on dedicated hosts, and cross-host checks on association routes and invitation acceptance.
- Daily Hangfire audit verification, persisted check outcomes, and a status command for independent monitoring of invalid, failed, missing, or stale checks.
- Automatic discovery of existing and newly provisioned associations from a read-only UUID directory, with explicit target lists still supported.
- External checkpoints for association and global security audit chains, with one-shot and scheduled checks against independently retained sequence and hash pairs.
- An automated PostgreSQL backup and restore drill that accepts a current backup and rejects a backup missing checkpointed history.
- Optional webhook delivery for audit status and integrity failures, with a synthetic alert command and a receiver routing runbook.
- Audited per-association overrides for supported read permissions, with independent approval and request-time enforcement.
- Settings template preview and selective copying from HOA defaults, condominium defaults, or another managed association, with destination approval for sensitive changes.
- Responsive officer workspace with prototype styling, light and dark themes, and association-scoped navigation for invitations, members, unit access, turnover, settings, and audit history.
- Prototype dashboard with ledger-backed collections, assessed units fully paid, receivables, and delinquency, plus 12-month collections history and pending deposit review.
- Units and members directory with unit-code search and a side drawer for reviewing and managing access grants.
- Settings grouped into panels for billing, payments, association details, and role permissions.
- Prototype menu groups for the six original role journeys, with planned destinations visible and existing tools gated by association permissions.
- “Powered by All I Need” credit on account entry and workspace screens, with the corporate code-tag favicon.
- Dedicated Board Approvals queue for settings decisions, with independent approval enforced by the API, and an Audit log table with search across loaded events.
- Optional board resolution PDFs saved with settings approvals, recorded by digest in the audit log, and downloadable from association-scoped history.
- HOA and condo property locations, unit area, dated ownership and occupancy, and effective bill-to selection with an owner fallback at lease end.
- Excel opening-balance import for existing units, with row validation, a per-unit treasurer review queue, and immutable opening entries created at sign-off.
- Excel bulk creation of units and dated occupancies, with sheet and row validation, confirmation, and an audited receipt.
- Unit dues class and share weight, plus audited parking, storage, and other billable spaces with area, rate class, and active status.
- Effective-dated rate rules with independent approval and board resolution evidence, plus a per-unit dues preview with space rollup and input checks.
- Treasurer-reviewed monthly dues runs, with duplicate-run protection, immutable charge entries, and references to approved rates and the effective settings snapshot.
- Opt-in scheduled monthly dues in Philippine time, with independent approval, shared manual-run validation, and audited system posting.
- As-of unit statements combining signed-off openings and posted dues, with access for treasurers, association managers, and owners with active unit grants.
- Treasurer reversals of posted unit and space dues, with an exact offset, recorded reason, and audit event.
- Cash and check recording from Collections, the dashboard, and unit statements, with immutable credits, audited posting, and duplicate protection for retries.
- Treasurer reversals for office payments, with required reasons, audited offsets, and original entries preserved on statements.
- Owner deposit-slip submission and a staff review queue with private proof, recorded decisions, and one ledger credit per verified bank reference.
- Treasurer matching of verified deposits to bank statement lines and append-only corrections that preserve the original credit and reconciliation history.
- Audited resident-grant links for designated bill-to tenants, with lease-period statements and deposit submission scoped to active grants and terms.
- Audited in-app statement delivery for posted runs, with current bill-to routing, recipient counts, and duplicate protection.
- Statement email batches to verified bill-to accounts, with current eligibility checks, audited relay outcomes, and one attempt per account and run.
- Association-scoped billing email verification and staff-initiated deposit decision notices, with one recorded relay attempt per decision.
- QR Ph sandbox checkout with a saved quote, tenant- and payer-scoped attempt history, test-only PayMongo session creation, and a return status on Resident Home.
- Signed PayMongo test webhooks matched to the saved QR Ph checkout and accepted total. Confirmed payments post once to a separate sandbox ledger and display a payer-only acknowledgment.

## Product and brand direction

Use **KomunidadPH Prototype (2).html** as the design and workflow baseline for all seven role journeys. This revision expands the Developer workspace into a multi-project portfolio. Use the Product and Technical MVP specs for access rules, business rules, and pilot acceptance. Match the prototype’s page order, navigation groups, tables, panels, drawers, dialogs, and mobile journeys as each feature ships. Production role navigation and actions follow verified association memberships and server-side permissions. Translate the prototype’s role picker, sample data, reset, simulated checkout, and simulated scans into verified role access, persisted records, provider checkout, and real pass validation.

| Reference | Proposed use |
| --- | --- |
| KomunidadPH prototype | Product identity and layout. Keep the KomunidadPH name, teal and amber interface, Space Grotesk headings, Inter body text, light and dark themes, and layouts suited to each role. |
| All I Need I.T. Solutions brand guidelines | Use “Powered by” and the full company lockup in account entry and workspace footers. Use the primary gradient lockup from the PDF’s web example with its original proportions, clear space, and at least 200 pixels of visible logo width. Set it on a light field in both themes. |
| Supplied horizontal PNG and favicon | Use the supplied code-tag favicon in the browser tab. Keep the supplied flat lockup available as a reference for print applications. |

## Prototype coverage

| Prototype screens | Workflows to deliver | Current coverage |
| --- | --- | --- |
| Treasurer and board Dashboard | Four finance indicators, collection history, attention queue, fund balances, upcoming deadlines, and treasurer payment and deposit shortcuts | Ledger-backed finance metrics, collections history, pending settings and deposits, upcoming handovers, compliance reminders, and payment and deposit review shortcuts are available. Fund balances are pending. |
| Units and members | Search and status filters, Excel import and sign-off, ownership and bill-to details, ledger drawer, payment and reversal actions, payment plan entry | Unit drawer, bulk unit and occupant import, opening-balance import and sign-off, dues reversals, office payment entry and reversals, and installment offers are available. Status filters are pending. |
| Collections and Billing | View deposit proof, verify or reject with a reason, reconcile and correct verified deposits, record cash or check, review rate rules, generate dues once, and deliver statements | Deposit review, manual statement matching, verified deposit corrections, cash and check recording, rate review, dues previews, monthly posting, and in-app and email delivery are available. The treasurer can also send optional sign-in alerts by SMS to eligible residents with verified mobile numbers through a configured gateway. |
| Disputes and Payment plans | File charge disputes, pause penalties, uphold or waive with an audit record, offer installment terms and capture acceptance | Disputes, audited decisions and credits for dues and posted penalties, installment plans, plan-aware delinquency, and reviewed monthly penalty posting are available. |
| Expenses and Budget vs actual | Record expenses with evidence and fund assignment, route above-limit items to the board, compare actuals with approved budgets | Expense recording, private receipts, fund assignment, and audited decisions are available. Annual budgets require a board resolution and compare with approved expenses by category and fund. |
| Reports | Annual statement, delinquency, exceptions, good-standing list, board pack, member list, and downloads | Annual activity, board-signed fund reconciliation, the financial statement package, collections CSV, unit standing, exceptions, and the monthly board pack are available. HOA boards can save a dated roster reference and retain the externally signed master list. |
| Transparency page and Compliance calendar | Member-visible aggregates and documents, publication rules, deadlines, responsible officers, and reminders | Member-visible financial totals, board-approved PDF publication and withdrawal, tenant opt-in, audited calendar entries, and in-app and role-based email reminders are available. |
| Announcements | Post notices and issue emergency broadcasts, deliver them to residents and show them in the resident app | Audited in-app publication and withdrawal, emergency notices, an association-scoped resident feed, and officer-initiated email and SMS batches are available. Optional SMS uses community consent and a verified mobile number. Confirmed emergencies use verified numbers for eligible recipients. |
| Maintenance and Vendors | Resident requests with photos, staff or vendor assignment, status updates, vendor records and document expiry eligibility | Residents can file requests with a private photo and track their status. Authorized staff can triage, assign staff or eligible vendors, and resolve requests. The vendor directory tracks required documents, expiry dates, ratings, and completed jobs. |
| Settings, Approvals, and Audit log | Grouped rules with sensitive-change approval, reason and history, board approval queue for settings and expenses, filterable audit history | Grouped settings, a board queue for sensitive settings and above-limit expenses, and a searchable audit table are available. |
| Privacy requests | Resident correction and data export requests, officer processing and closure, notification and audit history | Private intake and in-app responses, administrator-approved JSON downloads, opt-in email updates for closed requests, and metadata-only audit records are available. Corrections and broader requests still use manual fulfillment. |
| Resident Home and Statement | Balance and dues, deposit submission, itemized statement and charge disputes, year-end summary, transparency, and announcements | Home shows the selected unit’s posted balance, net dues and penalties, and the resident’s open disputes. It opens the matching statement or deposit form and previews permitted spending and announcements. Assigned owners and linked bill-to tenants can receive statements, submit slips, file disputes and view their outcomes, verify a billing email, opt in to statement SMS, and download a year-specific summary of posted balances and movements. |
| Resident checkout | Method selection, fee disclosure, review, hosted checkout, verified payment posting, and receipt | Owners and linked bill-to tenants can review a quote against their posted balance. Signed PayMongo test events record a verified QR Ph payment and acknowledgment in the sandbox. Pilot merchant testing, settlement reconciliation, and live rollout remain pending. |
| Resident Visitors, Requests, and Profile | Create visitor passes and show QR/code, submit maintenance requests, manage privacy requests and optional consent | Owners and linked residents can issue and revoke passes, share QR links or images, retrieve fallback codes, and follow their own maintenance requests. Profile shows masked contacts and supports verification and removal of a Philippine mobile number per association through a configured SMS gateway. Residents can open preselected correction or export forms and save optional community consent per association. |
| Guard Main gate | Scan or enter a pass code, validate the entry window and remaining uses, and log entries and exits | Guards can validate and consume a pass once, record one exit per visit, and see who remains inside across midnight. Daily entry and exit logs use Philippine time. Residents can see their own visits. Officers can preview and approve retention, and an opt-in worker removes eligible records in audited batches. |
| Property manager Portfolio | Authorized association list, collection and receivables summaries, work queues, and association selection | Active property managers can open the shared portal portfolio, compare association finance and work summaries, and open a dashboard or maintenance queue. Each association’s privacy acknowledgment governs access to its metrics. |
| Developer All projects | Show authorized projects with portfolio totals, developer dues by project, the next turnover, and a table with stage, units, sales, occupancy, collection rate, and readiness. Open the selected project or invite buyers with explicit project, recipient, and unit selection. | The shared portal shows authorized projects, planned and registered units, recorded sales and occupancy, posted-ledger collection rates, authorized developer dues, turnover targets, and live checklist completion. Representatives can invite a buyer for a selected sold unit by private link or configured email. |
| Developer Manage projects | Add and edit project details, including name, town, planned unit and phase counts, target turnover, and the Subdivision or Condominium template. Provision a separate association for each project and display its team count and association status. | A current Developer Representative appointment in a source association authorizes separate project provisioning using the appropriate association defaults. Project representatives can edit metadata and pre-handover stage. Active team counts are available. |
| Developer Team and access | Invite staff through the existing identity flow, with a role and selected projects. Show team assignments in a project matrix, require MFA, audit grants and removals, and display ended access for turned-over projects. | Representatives issue project-specific invitations for four staff roles. The matrix shows current, scheduled, expired, and revoked appointments. Staff complete MFA. The approved handover ends developer appointments in the selected project. |
| Developer Project overview | Show the selected project’s location, phases, turnover target, unit, sales, occupancy, and collection metrics, lifecycle stage, readiness, and assigned team. Provide a project switcher on the overview, readiness, unsold units, and handover screens. | The overview shows project details, lifecycle stage, recorded sales and other available metrics, developer dues for authorized roles, checklist completion, and the active team count. Project representatives also see assigned usernames and roles. The switcher preserves the selected project and view on reload. The selected project menu opens Dashboard, Units and members, Collections, Expenses, and Reports according to the account’s existing project permissions. |
| Developer Turnover readiness | Track readiness percentage, days to target, and open items. Collect evidence for reconciled records, registration, by-laws, unsold dues, election results, banking and signatories, outstanding work, common areas and plans, and vendor contracts. | Project representatives and turnover officers can complete or reopen eight items with evidence references. Readiness and open counts reflect saved records, and changes are audited. Posted developer dues and reversals automatically update the ninth item. |
| Developer Unsold units | Show the inventory, monthly dues, and outstanding amount by unit. Record and reconcile developer payments. Apply bill-to changes on the effective sale date while retaining posted billing history. | Representatives classify registered units and record sale dates. Monthly billing assigns developer liability by charge due date. Association payment officers can record a cash or check payment against the unit’s oldest developer charges, and the treasurer can reverse it. Prior developer charges and payments stay separate from the buyer’s statement. The buyer invitation flow grants Owner access to the specified sold unit on acceptance. |
| Developer Handover package | Show counts and export a permission-scoped package of ledger entries, members and units, documents, audit events, and outstanding items. Capture the incoming president’s and treasurer’s sign-offs and enforce the approved developer access cutoff. | The project switcher opens a live preview and scoped ZIP export. For sign-off, the board uses a saved ZIP with a shared digest. An association administrator verifies two distinct active officers against a board resolution. All nine checklist items must be complete. The cutoff is the later of the approved date and the second signature. |

For each delivery, review the corresponding prototype screen at desktop and mobile widths and in both themes. Exercise its normal workflow and empty, loading, error, and restricted states. Foundation flows for onboarding, invitations, recovery, and turnover retain their existing access controls and adopt the same visual system.

## Developer workspace delivery

1. **Project setup and portfolio.** Add All projects and Manage projects. Establish who can provision projects and edit project metadata before exposing those actions. Reuse the association provisioning and settings templates to give each project its own ledger, members, documents, privacy settings, and audit history. Track the lifecycle from Selling through Turned over. Derive portfolio metrics from authorized projects and distinguish planned counts from registered unit records. Use stored turnover dates and ledger data for summaries.
2. **Team access and project navigation.** Add Team and access, then the selected project’s menu in prototype order with Project overview, Turnover readiness, Unsold units, and Handover package. Offer Dashboard, Units and members, Collections, Expenses, and Reports where the project’s state and permissions allow them. Use the tenant-scoped `DeveloperRepresentative` membership as a starting point. Define who can invite staff and grant access, and map the prototype’s management, turnover, accounting, and customer-care roles to server-side permissions. Reuse the identity, invitation, and privacy flows for staff and buyers. Confirm SMS delivery requirements before enabling SMS. Verify that switching projects reloads the correct project, direct links enforce the same permissions, and revoking one assignment leaves other authorized projects accessible.
3. **Readiness and unsold dues.** Persist a checklist for each project with authorized edits, evidence, and audit history. Derive readiness, billing status, and outstanding dues from stored records. Reuse monthly billing and payment recording to settle unsold-unit dues, allocate payments to the applicable units or charges, and preserve prior postings when billing moves to a buyer.
4. **Handover and access transfer.** Pin the selected project’s board package, require the administrator’s board resolution reference and two verified signatures, and apply the later of the approved date and the second signature. The same rule applies to HOA and condo projects. All nine checklist items are mandatory. Developer terms are capped in the handover transaction and enforced on every request. Other projects and incoming board roles remain available.

## Next slices

1. **Run the PayMongo merchant pilot and reconcile settlement.** Confirm the pilot's merchant arrangement, enabled QR Ph capability, and settlement destination. Use the provider's simulation controls to exercise a hosted test payment and signed webhook against the sandbox ledger. Match the accepted principal and fee, posted sandbox acknowledgment, provider fees, and merchant settlement evidence before considering live rollout.
   The pilot needs the deployed HTTPS origin and association UUID. The preflight and read-only ledger query are ready. [Pilot acceptance](settings.md#pilot-acceptance)

Run deployment acceptance alongside implementation once a target environment and GitHub remote are available. Verify hosted CI, public subdomain routing, key-ring recovery, and delivery of audit alerts to the selected monitoring receiver and on-call recipients. Phase 1 pilot readiness also requires verified import, opening balance, ledger, and payment workflows.

## Progress reporting

Include the estimated overall completion percentage in each completed milestone's wrap-up. Weight the full plan by scope and use the prototype coverage and verified work to update the estimate.

| Workstream | Share of overall scope | Estimated completion |
| --- | ---: | ---: |
| Foundation and design | 15% | 95% |
| Core finance and officer reports | 25% | 97% |
| Member and administrative pilot workflows | 15% | 97% |
| Resident operations, guard, and property manager journeys | 20% | 95% |
| Developer workspace | 20% | 100% |
| Live deployment acceptance | 5% | 30% |

**Estimated overall completion after sandbox payment verification is 94%.** The weighted estimate increased from 92.95% to 93.55% and is reported to the nearest whole percent.
