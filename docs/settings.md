# Association settings

The settings engine resolves each value from the latest effective approved version. It uses an HOA or condominium default until an approved version takes effect. Settings changes leave an immutable history and an association audit record.

## Settings available

| Setting | Default | Allowed values | Approval |
| --- | --- | --- | --- |
| Unit label | Lot for HOAs and Unit for condominiums | Lot or Unit | Direct |
| Billing grace days | 0 | Whole numbers from 0 to 60 | Direct |
| Monthly late penalty | 0 (off) | Whole percentages from 0 to 100 | Second-officer approval |
| Treasurer approval limit | ₱20,000 | Whole pesos from 0 to 100,000,000 | Second-officer approval |
| Scheduled monthly billing day | Off | 0 for off, or 1–28 in Philippine time | Independent approval |
| Visitor and gate log retention | Off | 0 for off, or 1–3,650 days | Independent approval |
| Association absorbs the payment fee | Off | On or off | Direct |
| Enable convenience fees | Off | On or off | Second officer |

The dues engine uses the billing schedule. The payment fee settings are reserved for the checkout workflow.

## Role permissions

Open **Settings → Role permissions** to propose a change. Each mapping applies to one association, starts from its role default, and needs approval by another authorized officer. Use **Pending approval** and **Change history** to review the proposal and decision. An approved change applies to existing sessions from its effective time. Each request checks the member's current roles and MFA before it uses the effective mapping.

| Role | Permission | Default |
| --- | --- | --- |
| Board member | Read audit history | Blocked |
| Treasurer | Read audit history | Blocked |
| Owner | Read assigned units | Allowed |
| Resident | Read assigned units | Allowed |
| Authorized representative | Read assigned units | Allowed |

Assigned-unit reading requires an active grant under a role that currently allows reading. Membership administration, role delegation, settings approval, and MFA rules are fixed platform controls.

## Copy settings from a template

Open **Settings → Copy settings from a template**. Choose **HOA defaults**, **Condominium defaults**, or enter the UUID of another association you manage. The default templates use the same catalog as new associations. Cross-association copying requires current settings-management access in both associations and uses the shared portal. When privacy acknowledgments are required, acknowledge the current notice in both associations.

Review the current and proposed values, select the differences to copy, and enter a reason. The copy creates audited setting versions in the destination and keeps the copied values independent of later changes in the source. Standard changes use the chosen effective time. Sensitive changes appear in **Pending approval** and require a second authorized officer in the destination. A pending or scheduled change for any selected setting blocks the entire copy. If the reviewed values have changed, review the template again before copying.

## Proposals and approval

Apply the `KomunidadDbContext` migrations and build the updated onboarding client. Use **Settings** to propose changes and **Approvals** to review pending changes.

Association Admins, Property Managers, and Developer Representatives can propose changes with an MFA session and the appropriate active membership. Choose a reason and optionally a future effective time. Direct changes take effect immediately when no future time is given. Convenience fees and role-permission changes require approval from a different Association Admin or Board Member with completed MFA. A rejected proposal remains in history. An approved change takes effect at the later of its requested time and its approval time.

The settings history records the proposal, reason, dates, and decision. PostgreSQL stores proposals, decisions, and snapshots in separate append-only tables with forced row-level security. A snapshot copies effective values and their source version IDs. Later changes leave that copy intact.

In **Approvals**, the deciding officer can attach a board resolution PDF up to 5 MB when approving a sensitive proposal. The file and approval commit together. Members with settings read permission can download the PDF from **Settings → Change history**. The audit entry records the SHA-256 digest and byte count. Resolution storage is append-only and association-scoped.

## API

These routes are relative to `/api/v1/associations/{tenantId}/settings`. Mutation requests use the existing antiforgery token.

| Method and path | Purpose |
| --- | --- |
| GET the base route | Read settings now, or supply `asOf` with an ISO 8601 timestamp |
| GET `/gate-retention-preview?days=365` | Count eligible passes, entries and exits and older open visits kept |
| PUT `/{key}` | Submit `value`, `reason`, and optional `effectiveAt` |
| GET `/history` | Read revisions newest first with optional `before`, `limit`, and `pendingOnly` |
| POST `/versions/{id}/decision` | Submit `approved: true` or `approved: false` as the second officer |
| POST `/versions/{id}/approval-with-resolution` | Approve as the second officer with raw `application/pdf` bytes, up to 5 MiB |
| GET `/versions/{id}/resolution` | Download the stored PDF with settings read permission |
| POST `/snapshots` | Capture the association’s current effective settings |
| GET `/snapshots/{id}` | Read captured values and source versions |
| POST `/templates/preview` | Submit `template` (`hoa` or `condominium`) or `sourceAssociationId`; receive differences and a `reviewToken` |
| POST `/templates/copy` | Submit the same source, the `reviewToken`, selected `keys`, `reason`, and optional `effectiveAt`; receive the new versions |

`GET /api/v1/associations/{tenantId}/role-permissions` returns the editable mappings with their effective values, defaults, and source versions. It also accepts `asOf`. `PUT` on the same path accepts `role`, `permission`, `granted`, `reason`, and optional `effectiveAt`. Use the `role` and `permission` values returned by `GET`. A successful `PUT` returns a pending setting version. Approve or reject it through the settings decision route above.

Reason codes are `routine_update`, `board_decision`, `policy_change`, and `correction`. Configuration consumers can use the resolver inside their own database transaction.

## Billing rate rules

Open **Billing** to propose and review effective-dated rates for units, parking, storage, and other spaces. Enter the amount in pesos. A different authorized officer approves the proposal with a board resolution PDF up to 5 MB. The rate is eligible from its effective date. Approval has to occur by that date in Philippine time. Rate history keeps the approved document and its audit digest.

**Dues preview** uses the latest approved rate effective for the selected date. A matching class-specific rate takes priority over the default rate of the same target. Flat and per-class rates charge the entered amount. Per-square-meter rates multiply by area, and per-share rates multiply by a unit’s share weight. The preview rounds each line to the nearest centavo and sums the unit and its active spaces. Missing rates, areas, or share weights flag the affected unit for review. The preview uses current unit and space inputs and creates no charges.

## Monthly dues runs

In **Billing → Monthly billing run**, enter the association’s due date and select **Review monthly run**. The review covers every unit and active space. The treasurer can post once all items have calculable amounts. Posting rechecks the review against the current property inputs, approved rates, and settings effective at the start of the due date in Philippine time.

Each run creates one append-only charge entry per unit and active space, with its approved rate ID, quantity, and amount in integer centavos. The run links to the settings snapshot. Each association has one monthly dues run. Retrying the same confirmed review returns its receipt. Reviewing a posted month displays that receipt.

### Scheduled monthly billing

In **Settings → Billing rules**, propose a **Scheduled monthly billing day** from 1 to 28. Use 0 to turn scheduled posting off. A second authorized officer must approve the change. The schedule must be in effect by midnight Philippine time on the selected date and remain active when the worker checks. Approve changes in advance for the intended month.

Apply the current migrations and deploy the updated API and frontend before enabling scheduled posting. Set `Billing__EnableScheduler=true` on the worker and configure `ConnectionStrings__Komunidad` with the runtime database role. The worker checks once on startup and every 15 minutes afterward. A delayed or restarted worker can catch up within the current Philippine month. Use the manual review for earlier months.

The worker uses the same rates, validation, settings snapshot, and ledger entries as manual posting. A manually posted month is already complete. Missing rates or billing inputs block all charges for that month. Review the monthly run for details and use the worker log to identify affected associations. The worker retries the current month and the receipt identifies a successful scheduled run.

## Statements of account

Open **Statement** from the workspace menu. Association managers can also open **Unit ledger and statement** in the unit drawer. Select an as-of date to view the signed-off opening, posted unit and space dues, reversals, payments, and running balance. The statement uses each entry’s effective date to determine which entries appear. It includes entries already posted when it was loaded and uses that cutoff as subsequent pages are opened.

Treasurers and association managers can read statements for their association. Owners can read statements for their actively granted units while their role allows unit reading.

### Statement delivery

In **Billing**, review a posted monthly run and select **Deliver statements**. The treasurer receives counts for delivered units, units already delivered, and units awaiting an eligible recipient. Delivery sends one notice per unit in the run. A retry can deliver to newly eligible recipients for skipped units.

An active bill-to tenant receives the notice through their linked Resident grant if the run’s due date falls within the lease. When the unit uses the owner default, delivery requires exactly one eligible Owner grant. An active tenant designation with no eligible account and an ambiguous owner assignment both leave the unit awaiting a recipient.

Recipients open **Statement → Delivered statements** to see up to 20 recent notices. Opening a notice loads the live statement as of the run’s due date. The statement can reflect subsequent postings dated within that period. The notice and statement continue to require valid access. The audit history records delivery.

After in-app delivery, the treasurer can select **Email delivered statements**. Each batch sends up to four notices to recipients who still qualify and have verified a billing email for the association. Select **Email next batch** while the receipt shows eligible recipients remaining. Each account gets one relay submission attempt per run, even if several units share that recipient. The message contains a sign-in link and leaves the statement details in the app. The receipt shows submitted and unconfirmed notices, previous attempts, and accounts awaiting a verified email. SMTP uses the existing `InvitationEmail` configuration.

With the SMS gateway configured, select **Text delivered statements** to send sign-in reminders to recipients who still qualify and have opted in using a verified association mobile number. Each batch attempts up to four accounts, with one attempt per account and billing run. Select **Text next batch** while the receipt shows recipients remaining. The receipt shows gateway submissions, unconfirmed results, skipped recipients, and prior attempts. Statement details stay in KomunidadPH. An uncertain gateway result remains recorded to prevent duplicate texts.

### Charge disputes

An assigned owner or linked bill-to tenant can choose **Dispute** on a posted unit or space charge in **Statement**. The tenant can dispute charges due within the linked lease. Enter a reason to submit the charge for review. Each charge can be disputed once. The filer can see its status and the decision reason in the statement while they still have access.

Board members and the treasurer open **Money → Disputes** to uphold or waive a charge and record their reason. Reviewers need MFA and another reviewer must decide any dispute they filed themselves. A waiver adds a full offsetting entry using the statement reversal date rules. Filing and decisions are audited. An open dispute requires a decision before a treasurer can reverse the charge. The penalty preview pauses a disputed charge until the decision.

### Monthly late penalties

An officer proposes **Monthly late penalty** in **Settings → Billing rules**. The rate defaults to zero and requires another authorized officer’s approval to take effect. In a unit **Statement**, expand **Late penalty estimate** for the current Philippine date and approved rate.

The preview applies the approved monthly percentage once to overdue, unpaid unit and space dues. Credits cover the opening balance and then the oldest dues first. A charge enters the calculation the day after its grace period ends. The preview rounds each estimate to the nearest centavo. Opening balances and accumulated penalties are excluded from the calculation. The preview uses the current approved settings and ledger position.

Open disputes pause the assessment on the affected charge. An upheld charge returns to consideration if it remains unpaid. A waiver or reversal removes the original dues from later assessments once the offset takes effect. A current payment plan protects the overdue principal it covers. For a tenant-billed unit, the assessment uses dues and payments from the current lease.

The treasurer opens **Billing → Monthly late penalties** and selects **Review monthly penalties**. After reviewing the entries, select **Post reviewed penalties** on the same Philippine date. The server recalculates the assessment and asks for a new review when eligible amounts or settings change. Each association can post one assessment per Philippine calendar month. A charge excluded at posting can be considered in the next month. Retries return the same posted assessment.

Posted penalties appear in the unit statement and dashboard receivables. Each entry links to its original dues, and the audit history records the assessment total, approved settings snapshot, and posting actor.

Eligible owners and linked bill-to tenants can select **Dispute** on a posted late penalty. For tenant access, the original due date and assessment date must both fall within the active lease. Board members and treasurers review these cases under **Money → Disputes**. Waiving the penalty adds a full credit, dated on the Philippine decision date. A treasurer can select **Correct** from the statement and enter a reason. Open disputes must be decided before a correction can be posted. Each penalty allows one credit. The statement preserves both entries, and the audit trail records who posted the credit and when. A penalty credit also reduces receivables and counts as an adjustment if the penalty was included in an accepted installment plan.

### Installment payment plans

Treasurers and property managers can choose **Create a plan** under **Money → Payment plans**, or use **Offer payment plan** in a unit statement. Choose a 3, 6, or 12 month term. The amount is the current posted statement balance as of the Philippine date. An offer requires owner billing and exactly one eligible owner grant. The first installment is due on the first day of the following month. Any rounding centavos are spread one at a time across the earliest installments so the schedule adds up to the reviewed balance.

The assigned owner reviews the amounts and dates in **Statement** and accepts the offer before the first due date. Acceptance requires the same owner assignment and posted balance. If terms change or the offer expires, an officer can withdraw the pending offer and send an updated one. The audit trail records offers, withdrawals, and acceptance.

Posted cash, checks, and verified bank deposits applied after acceptance cover the oldest installments first, including partial payments and prepayments. Reversing or correcting one of those payments removes its credit from the schedule. Reversals and waivers of dues covered by the agreement reduce its balance and appear separately from payments. An unpaid installment becomes overdue the day after its due date in the Philippines. A plan is complete once its remaining balance reaches zero. A new offer can follow a completed plan, and accepting the new agreement closes the prior allocation period.

Owners can see the amounts paid, adjusted, remaining, and overdue in **Statement**. Officers can see installment progress under **Money → Payment plans**. For a unit still billed to the assigned owner, a current plan keeps its covered arrears out of delinquency and the penalty estimate. New dues remain subject to ordinary aging.

### Bill-to tenant access

In the unit drawer, grant the renter **Resident** access to the unit. Under **Bill-to recipient**, designate their current tenant occupancy, then link their Resident account using **Save resident billing access**. An existing designation gains online access once the manager links its grant. The audit trail records link changes.

The linked tenant can open **Statement** while the occupancy is designated, their membership and grant are active, and their role allows unit reading. The tenant statement shows a lease-period balance, with no opening balance carried from before the lease. Corrections appear only when the original entry falls within the lease. Statement dates must be on or after the start date and before the end date. Access is checked on each request and ends when the designation or link is removed, the grant or membership ends, or the lease reaches its end at midnight Philippine time.

To correct posted unit or space dues, the treasurer selects **Reverse** on the statement entry and enters a reason. The reversal posts a separate credit for the full charge amount and keeps the original entry in the statement. It takes effect on the later of the charge due date and the association’s current date in Philippine time. Each charge can be reversed once, and the system records who posted the reversal and why.

### Cash and check payments

Treasurers and property managers can open **Collections**, select a unit, and choose **Record cash or check**. The same action is available in the unit statement. Enter the amount in pesos and optionally record the association’s BIR invoice number. The payment posts as a credit on the current Philippine date, with no convenience fee. A check entry records receipt at the office. Bank clearance and reconciliation are upcoming work.

The system retains the original payment and audits the recorder, amount, method, and date. Treasurers and property managers can see the recorded invoice number in the unit statement. A retry of the same submission returns the existing payment.

To correct an office payment, the treasurer selects **Reverse** on its statement entry and enters a reason. The reversal adds the original amount back to the unit balance on the current Philippine date. The original payment remains visible and is marked **Reversed** once the reversal appears in the selected statement. A payment can be reversed once. Retrying the same reversal returns the existing entry. The ledger retains the reason and the audit event records who posted the offset and which payment it corrects.

### Bank deposits

Owners with access to the unit and linked bill-to tenants can use **Statement → Bank deposits** to submit an amount, bank or provider, reference, and PNG or JPEG proof up to 2 MB. The same section shows the submitter the status of their own slips and any rejection reasons.

Treasurers and property managers can open **Collections → Bank deposit review**, view the slip, and verify the deposit or reject it with a reason. Verification posts one credit to the unit statement on the Philippine date of the decision. Pending and rejected slips leave the balance unchanged. An association can have one active credit per normalized bank and reference pair. Proof and decisions are retained, and the audit trail records the submitter and reviewer.

Turn off **Pending only** to review verified deposits. A treasurer selects **Reconcile** and enters the date, reference, and exact amount from the bank statement. Each statement line can be matched to one active credit per association and bank. Reconciliation records the match and keeps the posted credit amount. This workflow uses manual statement matching.

A treasurer selects **Correct** on a verified or reconciled deposit and enters a reason. The correction adds an offset to the statement on the current Philippine date and retains the original credit and any prior match. It releases the deposit reference and matched statement line for a replacement submission. Moving a credit to another unit requires a new submission and review for that unit.

### Deposit decision email

Under **Statement → Billing email**, an eligible owner or bill-to tenant can request a verification code, enter the latest code within 15 minutes, and remove the address at any time. The verified email applies to that association. The system encrypts the address and excludes it and the verification code from the audit log.

After recording a decision, a treasurer or property manager can turn off **Pending only** and select **Send decision email**. The system checks that the submitter still has access to the unit and a verified billing email. The message directs the submitter to sign in for the decision and omits deposit details. The system accepts one relay submission attempt per decision and reports whether the relay confirmed acceptance. The in-app decision remains available to the submitter.

Email uses the existing SMTP relay and public origin configured under `InvitationEmail`. Bank feeds, check clearance, and SMS delivery remain upcoming workflows.

### Expense recording and approvals

Treasurers open **Money → Expenses** to record an expense date, category, payee, amount, and the Operating or Reserve fund. Each submission requires a receipt or invoice as a PNG, JPEG, or PDF up to 2 MB. Treasurers and board members can download evidence from their association’s expense register.

Expenses at or below the limit go to the treasurer for a decision. Expenses above it appear in **Approvals → Expenses above the limit** and require a board member other than the submitter. The submission keeps the limit in force at the time of recording. A rejection requires a reason. The audit trail records submissions, decisions, and the evidence digest.

The register tracks expenses and approvals for payments handled outside KomunidadPH. Fund balances and quote requirements are pending.

### Budget vs actual

Under **Money → Budget vs actual**, treasurers propose a full budget for a calendar year with amounts per category and fund. The previous approved budget supplies the starting values for a revision. Each year can have one pending proposal. A different board member approves it with a PDF resolution or declines it with a reason. The last approved version remains in effect during review. The audit trail records every proposal and decision and the resolution digest.

Treasurers, board members, and audit committee members can view the report and download the approved resolution. Select a year and either the Operating fund, the Reserve fund, or both. Actuals include approved expenses dated in that calendar year through the current Philippine date. Each row compares spending with the full-year budget. Variance is budget minus actual, and spending in a category with a zero allocation appears as unbudgeted. Pending and rejected expenses are excluded.

### Annual financial activity

Treasurers, board members, and audit committee members open **Reports → Annual financial activity** and choose a calendar year. The report shows monthly gross collections, adjustments, and net collections alongside approved spending by category and fund.

Collections use posted cash, checks, and verified deposits. Reversals and deposit corrections reduce collections in the month they take effect. Expenses group by expense date and count once approved. The current year runs through the current Philippine date, and earlier years run through December 31.

Select **Export collections CSV** to download the monthly collection totals in pesos. Each export is recorded in the association audit trail.

### Annual statement reconciliation

In **Reports → Annual financial activity**, select a completed calendar year. The treasurer uses **Prepare reconciliation** to record opening and independently verified closing balances for Operating and Reserve, allocate ledger net collections across the two funds, and cite the supporting records. Other movements such as transfers, bank fees, and timing differences require an explanation. For each fund, the app checks that opening balance plus allocated collections and other movements, less approved expenses, equals the verified closing balance.

A board member other than the submitter can sign off with a board resolution reference or return the revision with a reason. Changes to the recorded collections or expenses require a fresh review before sign-off. The signed reconciliation CSV preserves the submitted amounts, ledger fingerprint, and sign-off details. Later changes to recorded activity are flagged alongside the earlier revision. The Audit Committee can review the history and download signed revisions.

This worksheet supports financial statement preparation. Officers verify bank clearance and reconcile against their supporting records. [Republic Act No. 9904, section 17](https://lawphil.net/statutes/repacts/ra2010/ra_9904_2010.html)

### Annual financial statement package

Open **Annual statement package** on the latest signed reconciliation for the year. The treasurer uploads the completed, signed financial statement PDF. Add separate certification and attestation or an external audit report when applicable. Each PDF can be up to 5 MB. For HOAs, review the annual financial statement requirements and applicable external audit rules in section 64. [DHSUD Department Circular No. 2024-018, section 64](https://dhsud.gov.ph/wp-content/uploads/Laws_Issuances/05_Department_Circulars/2024/Department%20Circular%20No.%202024-018.pdf)

The ZIP contains the uploaded PDFs, a signed fund reconciliation CSV, an expense summary by fund and category, and a manifest that identifies the revision and lists each file’s SHA-256 hash. The board and Audit Committee can review and download packages. The treasurer can save a corrected package as a new version. If recorded activity changes or a newer reconciliation is signed, prior packages stay available as archived copies.

The treasurer supplies the formal statement and verifies the applicable signatures, certifications, and audit evidence. The app packages those records from a calendar-year close. Officers handle submission separately.

### Delinquency report

Board members can open **Reports → Delinquency report** to review units with unpaid dues in at least two periods beyond the billing grace window. The report shows the Philippine reporting date, the grace period, and each unit’s overdue periods, overdue dues, and total outstanding balance. The outstanding balance can include opening balances, newer dues, and net posted penalties.

The report and dashboard use the same ledger and apply the same payment plan rules. The report identifies units by code. Residents and other roles have no access to the unit-level report.

### Members in good standing

Board members can open **Reports → Members in good standing** to see the count and unit codes in good financial standing as of the current Philippine date. The report starts with all registered units and excludes the units listed in the delinquency report from the same ledger snapshot. A current plan protects covered arrears. Dues outside the plan still count toward delinquency.

The list includes each unit once, including units without posted dues. It shows financial standing by unit. Voting eligibility, vote weights, and quorum follow the association’s governing rules.

### Monthly board pack

Treasurers, board members, and audit committee members can open **Reports → Monthly board pack**, choose a month, and download the PDF. It shows gross collections, payment adjustments, net collections, and approved expenses for that month. The current month runs through the current Philippine date. Earlier months run through month-end, using the records available when the pack is generated.

The budget table compares the latest approved annual budget for the selected year with approved spending through the chosen month. Open items show association-wide counts on the date the PDF is generated, covering unreviewed deposits, unresolved disputes, and expenses, budget proposals, and settings changes awaiting decisions.

### Member list for DHSUD

HOA board members can open **Reports → Member list for DHSUD** and download a draft CSV. It uses active owner and co-owner records on the current Philippine date, sorts by recorded name, and lists each person once per lot or unit. Where both ownership roles are recorded for the same person and unit, the export shows Owner. Phase and block come from the property hierarchy and are blank if unrecorded. The CSV includes the existing lot or unit code.

Select **Save roster reference** to keep a dated copy of those property records. Verify the draft against the association’s official membership register and prepare the final master list. For the annual HOA reports, section 64 calls for the secretary to certify the list and the president to attest to it. Government-assisted programs have a separate certification provision. The regular HOA registration checklist also calls for members’ addresses and signatures. [DHSUD annual reporting rules, section 64](https://dhsud.gov.ph/wp-content/uploads/Laws_Issuances/05_Department_Circulars/2024/Department%20Circular%20No.%202024-018.pdf) · [Regular HOA registration checklist](https://dhsud.gov.ph/wp-content/uploads/Downloadable_Forms/HOA/HOA_Forms/Documentary%20Requirements%20-%20Regular.pdf)

Select **Record signed roster** to save the final PDF and the signers’ names. The board member verifies the signatures and supporting records before upload and handles filing separately. The signed PDF and the reference CSV remain separately downloadable. Each capture can hold one signed PDF. To record a correction, save a new reference and attach the corrected PDF. The audit trail records the officer, date, reference row count, and file hashes without names or document contents.

### Exceptions report

Treasurers, board members, and audit committee members open **Reports → Exceptions report** to review dues and penalty waivers, reversals and corrections, rejected bank deposits, and approved or rejected settings decisions. Filter by exception type or the date it was recorded in Philippine time. A financial credit appears once, including when it came from a waiver.

Rows show the unit code or setting key, the amount where applicable, and the audit sequence for follow-up. Settings decisions show the effective time when one was recorded. Receipt files, bank references, and private notes are kept in their respective workflows. Loading another page uses the same audit snapshot. Apply the filters again to include newly recorded events.

### Dashboard finance totals

Association administrators, treasurers, board members, and property managers can view finance totals for their association. The dashboard uses a consistent snapshot as of the current Philippine date.

- **Collected this month** and the 12-month chart show net posted cash, checks, and verified deposits. Payment reversals and deposit corrections reduce collections in the month they take effect. Pending and rejected deposits leave the totals unchanged.
- **Units fully paid** counts units with a posted opening entry or dues that have no positive balance. The percentage uses those assessed units as its denominator.
- **Total receivables** adds each unit’s positive balance, including signed-off opening balances, eligible dues, and posted penalties net of credits. Each unit’s credits apply to its own balance.
- **Delinquent units** counts units with unpaid amounts in at least two dues periods beyond the current billing grace window. The dashboard applies credits to the opening balance and oldest dues first and excludes arrears covered by a current payment plan. Outstanding dues outside the plan and arrears restored by corrections still age normally.

The dashboard also shows pending deposits to authorized reviewers. Fund balances and expenses require their own workflows.

### Member transparency page

Owners and authorized association officers can open **Transparency page** from their workspace. It shows net collections and approved spending from January 1 through the current Philippine date, a breakdown of spending by category, and total receivables. The paid-unit percentage uses assessed units with no outstanding balance. These figures use the same posted ledger and approval rules as the officer reports.

The summary contains association totals. Individual balances, resident names, receipts, and bank references stay in their access-controlled workflows.

In **Settings → Transparency**, association administrators can enable **Tenants can see the transparency page**. It is off by default. When enabled, an active resident membership and a valid grant linked to a current lease are required. The association can switch the setting off at any time. Bill-to assignment continues to control access to individual lease statements.

In **Transparency page → Documents**, active board members can confirm board approval and publish a member-facing PDF of up to 5 MB. The list uses the same audience as the financial summary. Upload the approved copy intended for members. Expense evidence and board resolution attachments stay in their original workflows.

Board members can withdraw a document. Withdrawal removes it from the list and disables its download link. A replacement is a new publication. The association audit trail records the publisher or withdrawing officer, category, and file digest.

### Compliance calendar

Association administrators, board members, and property managers can open **Compliance calendar** to add or edit an association deadline and mark it complete or reopen it. Treasurers can view the calendar. Enter the due date confirmed by your association, the responsible officer or team, and the source, such as a regulation, by-law, contract, or vendor document.

Status uses the Philippine date. Each open deadline appears under **Coming up** on the officer dashboard once it falls within its reminder window, up to three entries at a time. The window can range from 0 to 90 days, and overdue deadlines stay eligible until completed. The calendar retains completed deadlines, and the audit log records changes without titles or responsible names.

To send email as well, choose an **Email recipients** role on the deadline. Officers use **Compliance email** to verify their own association email. Billing notices and compliance reminders share that verified address. Existing deadlines and entries set to **In-app reminders only** continue to appear on the dashboard.

The API checks every 15 minutes when `Compliance__EnableEmailReminders=true` and the `InvitationEmail` SMTP settings and shared HTTPS public origin are configured. It checks active membership and the verified address again before sending. Email is attempted once per deadline, due date, and recipient, from the start of the reminder window through the due date in Philippine time. Completed and overdue items stay out of the email queue.

The email links to sign-in and keeps deadline details in the calendar. The audit trail records the claim and whether the relay confirmed submission. An unconfirmed submission can include an interrupted or failed attempt. Automatic retries of unconfirmed submissions could duplicate an email, so the dashboard remains the place to check the deadline.

### Announcements

Association administrators, treasurers, and board members can publish a **New announcement** or an **Emergency notice** from the Announcements page. Emergency notices require confirmation and are labeled in the feed.

Owners and residents linked to a current lease can read their association’s notices. A resident can access announcements even when someone else is responsible for the unit’s bill. Property managers can read the feed. Authorized publishing officers can withdraw a notice, and the association audit trail records publication and withdrawal without including the title or message text.

Owners and eligible residents can verify an address under **Announcement email**. The association uses the same verified address for announcements, billing notices, and compliance reminders where applicable.

After publishing, an officer can select **Review email delivery** and **Send email batch**. The API uses the existing `InvitationEmail` settings and attempts up to four eligible accounts per batch. Each email contains a sign-in link to the association workspace. The announcement text stays in the app. The receipt shows relay submissions, unconfirmed attempts, attempts awaiting a recorded outcome, and eligible accounts with and without verified addresses.

Each account can be attempted once per notice, including when relay submission is unconfirmed. Withdrawal stops new batches. The audit trail records attempts and relay outcomes without addresses or message text.

With the SMS gateway configured, select **Review SMS delivery**, then **Send SMS batch**. Optional announcements can be texted to eligible owners and linked residents who have verified an association mobile number and enabled **Community events and promos**. For a confirmed emergency, eligible recipients with a verified association mobile number can receive the SMS regardless of their community preference. A publishing officer starts each batch manually.

SMS sends up to four reminders per batch and makes one attempt per account and notice. Before dispatch, the app rechecks the notice, the recipient’s current access, the verified number, and community consent where required. The SMS asks recipients to sign in to read the notice. The receipt shows counts for gateway submissions, unconfirmed results, skips, pending outcomes, and recipients remaining.

### Visitor passes

Owners with an active unit grant and residents with a current linked lease can open **Visitors**. Select an eligible host unit, enter the visitor’s name, and choose a window within one Philippine calendar day. The membership and unit assignment must cover the visit. A time of 12:00 AM in the end field means midnight at the end of the selected day.

Save or share the QR when creating the pass. The app keeps only a hash of the QR token and supplies the original once. The share link redraws the QR in the visitor’s browser without exposing the visitor’s name, unit, or fallback code. The token is in the URL fragment so opening the page keeps it out of the HTTP request path. The host can still retrieve the six-digit fallback in **My passes** while the pass remains active or scheduled and the host has eligible unit access.

Select **Revoke pass** to withdraw an unused pass before expiry. After a guard logs entry, the host sees **Used at the gate** and the fallback code is removed from the history view. The audit trail records issuance, revocation, and entry metadata. Visitor names and fallback codes are encrypted. Keep the API Data Protection keys available across deployments. SMS sharing remains planned.

### Main gate

Guards open **Main gate**, scan a pass with the device camera, choose a QR image, or enter the six-digit fallback. A successful check shows the visitor’s name, host unit, time window, and remaining entry. The camera needs an HTTPS connection and browser permission. The QR image picker and fallback work without camera access.

Select **Log entry** when admitting the visitor. The app rechecks the time window, revocation, host access, and remaining use before recording entry. Once logged, the pass is consumed. **Today’s entries** shows arrivals for the current Philippine day.

When a visitor leaves, find them under **Visitors inside** and select **Log exit**, then **Confirm exit**. The list includes open visits from earlier days. Exit logging works after the pass expires or the host’s unit access ends. **Today’s exits** shows departures by Philippine date. The host sees the departure in their pass history. Entry and exit are separate audit events, and the same confirmation can be retried after a connection drop.

### Visitor and gate log retention

Open **Settings → Visitor records** and select **Preview retention** to count records for a proposed duration. The preview starts at 365 days when the current policy is off. Select **Change** to propose a duration. In **Approvals**, a different authorized officer can preview the proposed duration and decide whether to approve it. Use an independently approved value of 0 to pause future removal.

Retention uses midnight Philippine time on the date obtained by subtracting the approved number of days from the current Philippine date. A pass is eligible once its expiry reaches the cutoff. If the pass was used, the recorded exit must also reach the cutoff. The preview counts older open visits separately so guards can still find them under **Visitors inside**.

The worker also requires `GateRetention:EnableScheduler=true` (environment variable `GateRetention__EnableScheduler=true`). Enable it after applying the migration. The worker checks effective approved settings on startup and hourly. It removes up to 500 eligible passes and their associated logs per association per sweep. Each nonempty batch leaves an audit event with the policy version, cutoff and counts. Existing audit events are retained. Database backups follow their own retention policy.

### Maintenance requests

Owners with a current unit grant and residents with a current linked lease can open **Requests → New request**. Choose a unit and category, describe the issue, and optionally attach a JPEG or PNG up to 2 MiB. **My requests** shows the signed-in requester’s own submissions and their latest status.

Association administrators, property managers, building administrators, and admin staff open **Maintenance** with MFA. Select a request to read its details or download its photo. Assign an active staff member or eligible vendor, then move the request from **New** to **In progress** to **Resolved**. Clear **Open requests only** to review resolved items. Residents see the assigned vendor’s business name or that association staff were assigned. Staff account names are visible in the officer queue.

Request text and photos are encrypted with the API Data Protection keys. Photo downloads require current access, and audit entries record status and assignment changes.

### Vetted vendors

Maintenance officers can add and edit entries under **Vendors**. Treasurers can view the directory. Add the documents the association requires for each vendor’s work and mark them verified after review. A verified document with an empty expiry date is recorded as having no expiry. Ratings are optional and entered by officers. Completed jobs are counted from resolved maintenance requests assigned to each vendor.

Active vendors qualify for a new assignment when every required document is verified and current. The directory flags documents expiring within 30 days. An expiry date remains valid through that date in Philippine time. An expired or unverified required document blocks new assignments. Existing assignments remain visible and can be closed. Changes to vendor records and maintenance assignments are audited.

### Property manager portfolio

Sign in with MFA on the shared portal and select **Open property manager portfolio**. From an association workspace on that portal, use **All associations**. The portfolio lists associations where the signed-in account holds a current Property Manager membership. Each association’s privacy acknowledgment governs access to its summary. Select **Review notice** on a restricted row to continue through that association’s acknowledgment flow. Association-specific hostnames open their own workspaces.

The portfolio shows registered units, current-month net collections, receivables, open maintenance requests, and the next incomplete compliance deadline due today or later. Collection rates throughout the portfolio use the share of assessed units that are fully paid. The portfolio average gives equal weight to associations with assessed units and available summaries. Dates follow Philippine time.

Select **Open** to enter an association dashboard, or select its open request count to open Maintenance. Each selection verifies workspace access again. Summary access is recorded in the corresponding association’s audit history.

### Developer projects

Sign in with MFA on the shared portal and select **Open Developer workspace**. A current Developer Representative appointment in a source association gives the account access to **Add project**. Review that association’s privacy notice first when your deployment requires acknowledgments. Projects created through the Developer workspace grant access to their own records. Provisioning additional projects requires a current appointment in a source association.

Enter the project name, town, planned units, phase count, and target turnover date. Subdivision starts with HOA defaults, and Condominium starts with condo defaults. Each project gets a separate association and settings, ledger, and member records. The creator’s Developer Representative appointment in the new association carries the same expiry as their source appointment.

Use **Manage projects** to edit details and the pre-handover stage. The association template is chosen at provisioning. The target turnover date is for planning. Record the approved date in the board review.

**All projects** and **Project overview** distinguish planned units from registered units. Recorded occupancy counts units with a current tenant or household record. Collection rates use fully paid assessed units from the project ledger. Readiness comes from the turnover checklist. Recorded sales come from classified units with an effective sale date, and developer dues reflect posted charges and payment allocations.

### Developer team and access

On the shared portal, a Developer Representative can open **Team and access** for the projects where they hold a current appointment. Select **Invite team member** or **Assign projects**, enter an account username, and choose the staff role and up to 25 projects. A successful batch generates a separate private link for each project. The recipient accepts each invitation through the existing enrollment flow and completes MFA. Each staff appointment inherits the issuing representative’s current end date in that project.

Head of property management and Accounting staff can view their project’s collection rate. Turnover officers and Customer care staff get the project overview without finance summaries. Project creation, editing, and team management require the Developer Representative appointment.

Review pending invitations and active, scheduled, expired, or revoked assignments in the matrix. Cancel a pending invitation or revoke an accepted appointment for a specific project. Assignments in other projects stay available. Team reads and access changes are audited per association. Approved handover caps developer appointments in the selected project.

**Project overview** shows the active account count for the selected project. Project representatives can also see up to 20 active accounts with their current developer roles and open the complete matrix through **Manage access**.

### Project switcher and turnover readiness

On the shared portal, use **Switch project** from **Project overview**, **Turnover readiness**, **Unsold units**, or **Handover package** to stay on the same screen for another assigned project. The page link restores that project and screen on reload. Opening or switching projects checks the current appointment and privacy acknowledgment.

The selected project menu also offers **Dashboard**, **Units and members**, **Collections**, **Expenses**, and **Reports** when the account has the corresponding association permissions. These screens use the selected project’s records, and their links check those permissions again on reload. An expired developer appointment ends access granted through that appointment in the selected project.

**Turnover readiness** shows completed and open items, the percentage complete, and the days to the target date in Philippine time. Developer Representatives and Turnover Officers can update eight checklist items while the project is under developer management. Enter a document or record reference to mark an item done. The current reference stays in the project checklist. The audit trail records who changed the item, when, and the completion status and revision. The unsold-unit dues item follows the inventory and posted ledger.

### Unsold inventory and developer dues

Developer Representatives open **Unsold units** to classify registered units. Enter the date developer liability begins and, if known, the effective sale date. On the sale date, new dues fall under the unit’s regular bill-to setup. Billing reviews identify the developer charges before posting. Changes that would reassign a posted charge are blocked.

Developer Representatives, Heads of property management, and Accounting staff can review project developer dues. Association treasurers and property managers can **Record payment** after receiving cash or a check. The payment applies to the unit’s oldest outstanding developer charges, including charges from before a sale. The treasurer can reverse the receipt in **Payment history**. Developer charges and allocated payments are separate from the buyer’s statement. Association finance totals include both, and allocated receipts are audited.

The dues checklist item completes when every registered unit is classified, each current unsold unit has a posted assessment, and outstanding developer dues are zero. A new outstanding charge or payment reversal reopens the item.

### Buyer invitations

In **All projects**, select **Invite new buyers**, choose the project and sold unit, and enter the buyer’s account username. Units appear after their effective sale date. A unit with an existing Owner assignment or pending buyer invitation is unavailable. The representative can cancel an unused invitation and create a replacement.

Share the private link and username with the intended buyer. When invitation email is configured, enter the buyer’s address to submit the invitation through the relay. The app offers the private link if delivery is unconfirmed. Each link is single-use and expires after two days or when the issuing representative’s term ends, whichever comes first.

The buyer uses the existing enrollment flow to create an account or sign in and acknowledge the project’s privacy notice. Accepting the invitation grants Owner access to the specified unit. An existing active Owner membership keeps its term. Each additional unit requires its own invitation. The sale, unit’s billing setup, and legal ownership records use their existing management tools. The audit trail records invitation and unit-access changes.

### Handover package

Open **Handover package** from the selected Developer project or the project’s association workspace. Developer Representatives and Turnover Officers can preview it during developer management. Association administrators, board members, treasurers, and Audit Committee members can open it through their current project association role.

The package contains registered units and the turnover checklist. Unit management grants access to the ownership register and current unit assignments. The HOA roster permission also grants the ownership register. Finance report access grants the posted unit ledger and developer payment allocations. Transparency access grants published PDFs and their index. Audit access grants an event index containing sequence, date, action, and entity type.

**Export handover package** downloads a ZIP as of the export time. The manifest identifies the project, included sections, record counts, and file hashes. The audit trail records the archive hash. The ZIP supports up to 100,000 records and 32 MiB of published PDFs.

### Board sign-off and developer cutoff

A project board member or treasurer selects **Pin package for review**. Both signatories download the same saved ZIP and review its unit register, checklist, posted ledger, and published documents. A newly pinned package becomes the current review. Earlier packages and their recorded approvals remain in history.

After all nine items are complete, an association administrator uses **Verify board signatories**. Enter the incoming president’s Board Member ID, a different member’s Treasurer ID, the board resolution reference, and the approved turnover date. Both appointments must be active and cover the effective cutoff. Each officer signs the current package from their own session after confirming they reviewed it.

The second signature checks all nine items again. Developer access ends at the later of the second signature and the start of the approved date in Philippine time, for both HOA and condo projects. The server caps developer appointments in that project and enforces their terms on every request, including existing sessions. The incoming officers retain the original project records and saved package. Pinning, certification, signatures, and the cutoff are audited.

### Resident Home

Open **Home** as an owner or resident to see posted amounts for your assigned unit. Use **Unit for balance** when more than one unit is available. The amount due follows the same ledger and Philippine date as **Statement**. A linked bill-to tenant sees amounts within their current lease. If a unit has a credit balance, Home shows the credit separately.

**View statement** opens the selected unit’s ledger. **Upload deposit slip** opens the existing deposit form when the unit has an amount due and the account can submit it. A deposit affects the balance after an officer verifies and posts it. Home also shows your open disputes for that unit, recent announcements you can read, and the annual spending breakdown where permitted.

In **Statement**, select a calendar year and choose **Download year-end summary (CSV)**. A past year runs through December 31 in Philippine time. The current year runs through today. An active bill-to tenant receives only the part of the selected year within their authorized lease.

The CSV shows the balance brought forward, opening entries effective in the period, dues, penalties, payments, reversals and corrections, and the closing balance. Negative values reduce the balance. The summary uses the posted ledger at the time of download and reconciles to the statement for the same through date. The CSV includes the reporting dates and posting cutoff so readers can identify the snapshot.

### Online payment review

Open **Review online payment** from Home or Statement when the selected unit has a positive balance. Eligible owners and linked bill-to tenants can review the full balance or enter a smaller amount. The review shows the amount toward dues, the convenience fee for the selected method, and the total. The app calculates each quote from the current posted balance and effective association settings.

The MVP specifies PayMongo. Checkout review methods use the `qrph`, `gcash`, `paymaya`, and `card` keys. Configure only methods enabled for the pilot merchant at `CheckoutReview:Associations:<association-uuid>:Methods:<method>:Enabled`. New associations have no configured methods. PayMongo publishes standard rates, including a Maya rate that differs from the prototype sample. Confirm actual rates and capabilities for the pilot account. [PayMongo pricing](https://www.paymongo.com/en/pricing) · [Account capabilities](https://docs.paymongo.com/docs/account-settings-account-capabilities)

When convenience fees are disabled or the association absorbs them, the payer’s review shows a zero fee. Payer-funded methods require a reviewed `FeeScheduleVersion` and a matching `FeeBands` entry under the method, with inclusive `MinCentavos`, `MaxCentavos`, and `FeeCentavos` values. A method is omitted if the configured bands cannot quote the amount unambiguously. Card review is available under zero-payer-fee policies. Cash, check, and verified bank deposits remain available without a convenience fee.

The Technical MVP prefers a PayMongo Platforms sub-merchant for each association. The QR Ph sandbox handoff supports its association-owned account fallback. Leave the handoff disabled until a pilot test environment and merchant are available. Configure these values under `CheckoutSandbox:Associations:<association-uuid>` for that environment.

- `MerchantMode` set to `AssociationOwned`.
- `SecretKey` set through the server’s secret store using the pilot association’s `sk_test_` key.
- `PublicOrigin` set to the HTTPS origin of the pilot app. Enable `qrph` in the same association’s checkout review settings.
- `WebhookSecret` set through the server’s secret store to the association’s test webhook signing secret. Register `/webhooks/paymongo/sandbox/<association-uuid>` on the same HTTPS origin and subscribe to `checkout_session.payment.paid`. [Webhook setup](https://docs.paymongo.com/docs/developer-tools-webhook-setup-management)

Accepting a QR Ph quote saves the amount, fee, method, and policy version before contacting PayMongo. The session sends the reviewed fee as a line item when applicable and disables automatic fee pass-through. Repeated submissions using the same attempt ID return its stored status. If session creation cannot be confirmed, that attempt is retained for investigation. QR Ph has a ₱1.00 minimum total. Use PayMongo’s simulation controls during pilot testing because scanning even a test QR code with a real banking or wallet app can move funds. [Hosted Checkout](https://docs.paymongo.com/docs/payment-channels-hosted-checkout) · [QR Ph](https://docs.paymongo.com/docs/payment-acceptance-qr-ph) · [PayMongo test mode](https://docs.paymongo.com/docs/payment-acceptance-testing)

Both PayMongo return paths display the resident’s saved checkout status. Use **Refresh checkout status** when verification is pending. A valid signed test event must match the saved session and reference, exact PHP total, and QR Ph method. KomunidadPH records the principal and fee once in a separate sandbox ledger and displays the acknowledgment to the payer. The association’s statement balance stays the same. [Checkout Session events](https://docs.paymongo.com/docs/developer-tools-webhooks-events)

The receiver checks the signature over the original request bytes and accepts timestamps within five minutes of server time. Keep the app clock synchronized during the pilot. In PayMongo test mode, match the payment ID and gross charge to the sandbox acknowledgment, then compare PayMongo’s processing fee and net amount with the test payment record. Confirm the merchant’s configured payout destination in the dashboard. A settlement acceptance check needs payout evidence for that destination. The repository tests use simulated provider deliveries. [Webhook testing](https://docs.paymongo.com/docs/webhook-testing) · [PayMongo payouts](https://docs.paymongo.com/docs/money-movement-payouts)

#### Pilot acceptance

1. Apply the pending migrations to the pilot database. Set the association’s sandbox settings on the pilot API, register the webhook in PayMongo Test mode, and run the HTTPS preflight from outside the pilot host.

   ```powershell
   ./scripts/Test-PayMongoPilot.ps1 -PublicOrigin https://pilot.example.com -AssociationId '<association-uuid>'
   ```

   Expect database readiness to return HTTP 200, routing to show the matching association or a shared host, and the unsigned webhook probe to return HTTP 401. This probe checks that the receiver is configured and reachable from the runner. Confirm delivery from PayMongo using its **Event Deliveries** tab. A dashboard-generated sample event can verify delivery. Use a hosted checkout created by KomunidadPH to verify the saved quote and ledger entry. [PayMongo webhook testing](https://docs.paymongo.com/docs/webhook-testing)

2. With an authorized pilot resident and a positive balance, record the statement balance, accept a QR Ph quote, and complete payment using PayMongo’s test controls. On Resident Home, refresh the checkout status if it is pending. Record the acknowledgment reference, principal, fee, and total. Check that the statement balance still matches the starting amount.
3. Compare the acknowledgment to the sandbox ledger and PayMongo. In the pilot database, use the existing migrator connection to run this read-only query in `psql`. Replace the placeholder UUIDs with the pilot association ID and acknowledgment reference. The query excludes checkout URLs and raw webhook bodies.

   ```sql
   \set association_id '00000000-0000-0000-0000-000000000001'
   \set acknowledgment_reference '00000000-0000-0000-0000-000000000002'
   BEGIN READ ONLY;
   SELECT set_config('app.tenant_id', :'association_id', true);
   SELECT checkout.id AS acknowledgment_reference, checkout.provider_session_id,
          ledger.event_id, ledger.payment_id, ledger.principal_centavos, ledger.fee_centavos,
          ledger.principal_centavos + ledger.fee_centavos AS total_centavos, ledger.recorded_at
   FROM komunidad.sandbox_checkouts AS checkout
   JOIN komunidad.sandbox_payment_ledger AS ledger
     ON ledger.tenant_id = checkout.tenant_id AND ledger.checkout_id = checkout.id
   WHERE checkout.tenant_id = :'association_id'::uuid AND checkout.id = :'acknowledgment_reference'::uuid;
   ROLLBACK;
   ```

   Expect one row with matching session, payment, and gross amount. In the merchant dashboard, check the provider fee, net amount, and configured payout destination. Record whether payout evidence is available for the pilot.

### Privacy requests

Owners and residents can open **Profile** to see their account name, current authorized units, masked verified account mobile number, and masked verified association email. Select **Correct my details** or **Export my data** to start a privacy request with the corresponding type selected.

Under **Association mobile number**, enter a Philippine mobile number and select **Send SMS code**. Enter the eight-digit code within ten minutes. A pending replacement leaves the current verified number available until the new number is verified. **Remove association mobile number** clears the verified number and any pending code for this association. The profile displays only the last four digits of verified and pending numbers.

Turn on **Statement SMS alerts** after verifying the number to receive optional sign-in reminders for delivered statements. Alerts start off. Removing or re-verifying the number turns alerts off so you can choose whether to enable them for the verified number.

Configure `SmsGateway__Endpoint` with the HTTPS URL of the gateway adapter and `SmsGateway__BearerToken` with its bearer credential. The adapter accepts a JSON POST with `to` in international format and `message` as text. A successful HTTP response means that the gateway accepted submission. Keep the API Data Protection key ring available across deployments because the stored mobile numbers and verification digests are protected with it. Mobile changes are audited as verification and pending status. Requests are throttled, and five incorrect codes cancel the pending verification.

**Community events and promos** is an optional preference for the selected association. It starts off, and residents can enable it or withdraw it at any time. With a verified association mobile number, the preference allows optional announcement SMS. Changes are audited without contact details. Dues and safety notices remain part of the membership.

Owners and residents with active association membership can open **Privacy requests** to request access to their data, a correction, or an export. Their request history shows the status and any response. This workflow tracks requests for the three categories described by the National Privacy Commission. [Data subject rights](https://privacy.gov.ph/data-subject-rights/)

Association administrators use the review queue to identify the requesting account and post a response with a **Resolved** or **Declined** outcome. The response appears in the requester’s private history. For a resolved export request, select **Enable a seven-day data export for the requester** to grant download access when posting the response. Previously closed requests retain their original outcomes.

The requester uses **Download data export (JSON)** in their signed-in history. Each download generates a fresh file for that account and association. The file contains the membership records, unit access grants, deposit submission amounts and dates, privacy request statuses, and optional community consent linked to the account. Source documents, banking references, request and response text, and credentials stay outside this file. The app generates up to 1,000 records per section. Requests for additional records, data corrections, or larger exports go through the association’s manual process.

The download window closes seven days after approval and requires active association membership. Export files are generated on demand. The audit trail records approval and successful export generation without file contents.

Request details and officer responses are encrypted with the API’s Data Protection keys. The audit trail records submission, closure, and outcome metadata. Keep those keys available across deployments so the request text stays readable to authorized users.

Use **Privacy email** to verify the association email address, then select **Email my verified association address when this request closes** on an individual request. On closure, the app checks that the requester still has eligible association access and a verified address. It sends a generic sign-in email through the configured `InvitationEmail` relay. The request, response, outcome, and export stay in the private history.

Association administrators can select **Show closed requests** to see email attempts and relay outcomes. When an opted-in request still shows **Email update pending**, use **Send email update** after the recipient verifies an address or the relay becomes available. The app records a single attempt per request and preserves uncertain relay outcomes to avoid duplicate delivery.
