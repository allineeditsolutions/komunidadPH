export class ApiError extends Error {
  constructor(readonly status: number, readonly code: string) {
    super(code)
  }
}

const messages: Record<string, string> = {
  'auth.required': 'Sign in to continue.',
  'auth.invalid_credentials': 'The credentials or code did not match. Try again.',
  'auth.rate_limited': 'Too many attempts. Wait a minute and try again.',
  'invitation.invalid': 'This invitation is invalid, expired, or already used. Ask the administrator for a new link.',
  'invitation.sign_in_required': 'Sign in with the account named in the invitation to continue.',
  'invitation.account_invalid': 'Check the username and choose a password that meets the requirements.',
  'invitation.email_unavailable': 'Email delivery is unavailable. You can create a link to share manually.',
  'invitation.invalid_email': 'Enter a valid recipient email address.',
  'invitation.invalid_username': 'Use 3 to 64 letters, numbers, periods, underscores, or hyphens for the username.',
  'invitation.invalid_dates': 'Check the invitation and membership dates.',
  'invitation.privacy_notice_changed': 'The notice changed after this invitation was issued. Ask for a new invitation.',
  'privacy.notice_changed': 'The notice has changed. Refresh and review the current version.',
  'resident_profile.invalid_consent': 'Choose whether to receive community updates.',
  'resident_mobile.invalid_number': 'Enter a Philippine mobile number starting with 09 or +639.',
  'resident_mobile.invalid_code': 'The code did not match or has expired. Check it or send a new code.',
  'resident_mobile.retry_later': 'Wait one minute between SMS code requests.',
  'resident_mobile.unavailable': 'SMS verification is currently unavailable.',
  'statement_sms.invalid_consent': 'Choose whether to receive statement SMS alerts.',
  'statement_sms.mobile_required': 'Verify your association mobile number before enabling statement SMS alerts.',
  'statement_sms.unavailable': 'Statement SMS delivery is currently unavailable.',
  'checkout.invalid_amount': 'Enter an amount greater than zero and within your current balance.',
  'checkout.invalid_quote': 'Review your payment amount and method again.',
  'checkout.qrph_minimum': 'QR Ph requires a total of at least ₱1.00.',
  'checkout.changed_quote': 'This quote changed. Close this review and request a new quote.',
  'checkout.sandbox_unavailable': 'PayMongo sandbox checkout is unavailable for this association.',
  'checkout.not_found': 'This test checkout is unavailable.',
  'announcement.sms_unavailable': 'Announcement SMS delivery is currently unavailable.',
  'tenant.access_denied': 'This account does not have the required access to this association.',
  'membership.role_not_delegable': 'Your role cannot assign the selected role.',
  'recovery.invalid': 'The recovery details did not match or the code has expired. Check your details or ask for a new code.',
  'recovery.password_policy': 'Choose a password that meets the requirements.',
  'turnover.access_denied': 'Only association administrators can manage officer handovers.',
  'turnover.outgoing_term_unavailable': 'The outgoing officer must have a current term with a future end date.',
  'turnover.invalid_participants': 'Choose two different members and an eligible officer role. You cannot appoint yourself.',
  'turnover.invalid_term_end': 'The successor’s term must end after the handover.',
  'turnover.successor_not_member': 'The successor must already be an active member of this association.',
  'turnover.successor_mfa_required': 'Ask the successor to enroll an authenticator before scheduling.',
  'turnover.successor_term_exists': 'The successor already has an active or scheduled term in this role.',
  'turnover.already_scheduled': 'A handover is already scheduled for the outgoing term.',
  'turnover.review_required': 'Review the current handover dates before scheduling.',
  'turnover.already_effective': 'This handover has already taken effect.',
  'unit.invalid_code': 'Enter a unit code using letters, numbers, spaces, or . _ -.',
  'unit.duplicate_code': 'This association already has a unit with that code.',
  'unit.membership_required': 'The member must have an active membership with the selected role.',
  'unit.invalid_grant_end': 'Use a future end time within the member’s term. Residents and representatives need an end time.',
  'unit.grant_exists': 'This member already has an active unit grant for that role.',
  'unit.access_denied': 'Your role does not allow this unit action.',
  'unit.invalid_property_kind': 'Select a supported location, person, or relationship type.',
  'unit.invalid_property_parent': 'Select a parent location that matches this association’s property structure.',
  'unit.duplicate_property_node': 'That location already exists under the selected parent.',
  'unit.invalid_property_location': 'Select a block or floor in this association.',
  'unit.invalid_area': 'Enter a positive area with up to two decimal places.',
  'unit.invalid_occupancy_dates': 'Check the term dates. Tenants need an end date after their start date.',
  'unit.invalid_property_person': 'Enter a valid name or select a person from this association.',
  'unit.occupancy_overlap': 'This term overlaps an existing occupancy. Check the dates or end the preceding term.',
  'unit.invalid_bill_to': 'Select a current tenant of this unit or use the owner default.',
  'unit.invalid_resident_access': 'Select an active Resident grant for this unit and tenant occupancy.',
  'unit.invalid_share_weight': 'Enter a positive share weight with up to four decimal places.',
  'unit.invalid_rate_class': 'Use letters, numbers, spaces, periods, underscores, or hyphens for the class code.',
  'unit.duplicate_space_code': 'This unit already has a billable space with that code.',
  'unit.space_not_found': 'This billable space could not be found for the selected unit.',
  'settings.key_not_configurable': 'This setting cannot be changed.',
  'settings.role_permission_not_configurable': 'This role and permission cannot be configured.',
  'settings.template_source_invalid': 'Choose a default template or enter the UUID of a different association.',
  'settings.template_shared_host_required': 'Use the shared KomunidadPH portal to copy between associations.',
  'settings.template_source_notice_required': 'Open the source association and acknowledge its current privacy notice before copying.',
  'settings.template_review_changed': 'Settings changed after your review. Review the template again before copying.',
  'settings.template_selection_invalid': 'Select at least one setting from the review.',
  'settings.template_conflicting_change': 'A selected setting has a pending or scheduled change. Resolve it or exclude that setting.',
  'settings.invalid_value': 'Choose a value within the allowed range.',
  'settings.invalid_effective_at': 'Choose a future time or leave the field blank.',
  'settings.pending_exists': 'This setting already has a change awaiting a decision.',
  'settings.already_decided': 'This change has already been decided. Refresh the history to see the outcome.',
  'settings.independent_approval_required': 'The person who proposed this change cannot decide it.',
  'settings.resolution_invalid': 'Choose a board resolution in PDF format.',
  'settings.resolution_too_large': 'The board resolution must be 5 MB or smaller.',
  'import.invalid_workbook': 'Use an Excel .xlsx workbook.',
  'import.file_too_large': 'The workbook must be 2 MB or smaller.',
  'import.invalid_as_of': 'Enter a balance date that is today or earlier.',
  'import.invalid_flag_reason': 'Enter a short reason for flagging this balance.',
  'import.opening_already_reviewed': 'This balance was already reviewed. Refresh the list to see its status.',
  'import.workbook_changed': 'The workbook changed after validation. Validate it again before importing.',
  'billing.invalid_basis': 'Choose a supported calculation basis. Per-class rates need a class, and share rates apply to units.',
  'billing.invalid_amount': 'Enter a valid rate in pesos with up to two decimal places.',
  'billing.invalid_effective_date': 'Choose today or a future effective date.',
  'billing.rate_date_passed': 'The effective date has passed. Decline this proposal and submit a new rate with an updated date.',
  'billing.rate_exists': 'A pending or approved rate already exists for this target, class, and effective date.',
  'billing.rate_already_decided': 'This rate was already reviewed.',
  'billing.invalid_preview_date': 'Choose a valid preview date.',
  'billing.invalid_due_date': 'Choose a valid due date.',
  'billing.run_review_required': 'Review the monthly run before posting.',
  'billing.run_review_changed': 'The calculation or settings changed. Review the monthly run again before posting.',
  'billing.run_exists': 'A run is already posted for this month. Review the month to see its receipt.',
  'billing.run_not_found': 'Review a posted monthly run before delivering statements.',
  'statement.invalid_search': 'Search using up to 64 characters of the unit code.',
  'statement.invalid_date_or_cursor': 'Choose a valid statement date and refresh the statement before loading more.',
  'statement.outside_lease': 'Choose a statement date on or after the lease start and before the lease end.',
  'statement.total_out_of_range': 'The statement total exceeds the supported range.',
  'statement.invalid_reversal_reason': 'Enter a reason for the reversal using up to 240 characters.',
  'statement.charge_not_found': 'This charge could not be found for the selected unit.',
  'statement.already_reversed': 'This charge already has a reversal. Refresh the statement to see the entry.',
  'dispute.charge_not_found': 'This charge is unavailable for dispute.',
  'dispute.charge_unavailable': 'A dispute or reversal is already recorded for this charge.',
  'dispute.invalid_reason': 'Enter a reason of up to 240 characters.',
  'dispute.invalid_decision': 'Choose whether to uphold or waive the charge.',
  'dispute.already_decided': 'A decision has already been recorded for this dispute.',
  'dispute.review_required': 'Resolve the open dispute from the Disputes queue.',
  'dispute.not_found': 'This dispute could not be found.',
  'penalty.review_required': 'Review this month’s penalties before posting.',
  'penalty.review_changed': 'The assessment changed. Review the current penalties before posting.',
  'penalty.run_exists': 'This month’s penalty assessment is already posted.',
  'expense.invalid_details': 'Check the date, category, fund, payee, and amount.',
  'expense.invalid_evidence': 'Attach a PNG, JPEG, or PDF of up to 2 MB.',
  'expense.request_conflict': 'This request was already used for another expense. Start a new entry.',
  'expense.invalid_decision': 'Choose a decision and include a reason when rejecting an expense.',
  'expense.already_decided': 'A decision already exists for this expense.',
  'expense.not_found': 'This expense could not be found.',
  'budget.invalid_lines': 'Enter at least one budget amount and use each category and fund once.',
  'budget.invalid_year': 'Choose a calendar year from 2000 through 2100.',
  'budget.invalid_reason': 'Enter a reason for declining the budget.',
  'budget.request_conflict': 'This request was already used for another budget. Start a new proposal.',
  'budget.pending_exists': 'This year already has a proposal awaiting a board decision.',
  'budget.already_decided': 'A board decision already exists for this proposal.',
  'budget.not_found': 'This budget proposal could not be found.',
  'budget.total_out_of_range': 'The total approved spending exceeds the supported amount.',
  'report.invalid_year': 'Choose a calendar year from 2000 through the current year.',
  'report.total_out_of_range': 'The report total exceeds the supported amount.',
  'report.invalid_month': 'Choose the current reporting month or an earlier month.',
  'report.member_roster_requires_hoa': 'The DHSUD member list is available for homeowner associations.',
  'compliance.invalid_deadline': 'Enter a deadline name, a responsible officer or team, a due date, and a reminder between 0 and 90 days.',
  'compliance.not_found': 'This deadline could not be found.',
  'compliance.stale_deadline': 'This deadline changed. Refresh the calendar and reopen the deadline before saving.',
  'announcement.invalid_notice': 'Enter a title and message, and confirm the emergency designation if selected.',
  'announcement.not_found': 'This announcement is no longer available.',
  'announcement.withdrawn': 'Email delivery is closed for this withdrawn announcement.',
  'announcement.email_unavailable': 'The mail relay is unavailable. The announcement is available in the app.',
  'announcement.publication_conflict': 'This publication already exists or was withdrawn. Open a new announcement to try again.',
  'privacy_request.invalid': 'Choose a request type or outcome and enter a brief message.',
  'maintenance.invalid': 'Choose a unit and category and enter what needs fixing.',
  'maintenance.invalid_photo': 'Choose a JPEG or PNG photo up to 2 MB.',
  'maintenance.invalid_assignee': 'Choose an active association staff account.',
  'maintenance.vendor_ineligible': 'This vendor cannot take new assignments. Refresh and choose an eligible vendor.',
  'vendor.invalid': 'Enter a business name and service. Add at least one required document and use unique document names.',
  'vendor.conflict': 'This vendor record has changed. Refresh the directory and review the latest version.',
  'vendor.not_found': 'This vendor record is unavailable.',
  'project.invalid': 'Enter valid project details and a target turnover date. Planned units must cover the number of phases.',
  'project.conflict': 'This project record has changed. Refresh the project list and review the latest version.',
  'developer_readiness.invalid': 'Check the evidence reference and checklist status before saving.',
  'developer_readiness.conflict': 'This item changed or the project was turned over. Review the latest checklist.',
  'inventory.invalid': 'Check the inventory and sale dates before saving.',
  'inventory.conflict': 'This change conflicts with the recorded sale, posted charges, or project stage.',
  'inventory.payment_exceeds_balance': 'The payment exceeds the outstanding developer dues for this unit.',
  'inventory.reverse_payment_first': 'Reverse the allocated developer payment before reversing this charge.',
  'inventory.total_out_of_range': 'The developer dues exceed the supported reporting total.',
  'developer_buyer.invalid_search': 'Enter a unit code of up to 80 characters.',
  'developer_buyer.sold_unit_required': 'Choose a unit with an effective sale date in this project.',
  'developer_buyer.owner_exists': 'This unit already has a current or scheduled Owner assignment.',
  'developer_buyer.invitation_exists': 'This unit already has a pending buyer invitation.',
  'developer_handover.too_large': 'The available package exceeds the export size limit. Use the individual project reports for the records you need.',
  'developer_handover.invalid_review': 'Start a new package review and try again.',
  'developer_handover.review_not_found': 'This saved package is unavailable.',
  'developer_handover.invalid_certification': 'Enter two different member IDs, the board resolution reference, and the approved date.',
  'developer_handover.signatories_invalid': 'Both incoming officers need active appointments that cover the approved cutoff.',
  'developer_handover.readiness_incomplete': 'Complete all nine checklist items before the second signature.',
  'developer_handover.term_conflict': 'This developer appointment would extend past the approved cutoff.',
  'developer_handover.conflict': 'Review the latest saved package and the current handover status before continuing.',
  'project.not_found': 'This association has no developer project record.',
  'developer_team.invalid': 'Choose a staff role and between 1 and 25 different projects.',
  'maintenance.unit_access_required': 'Choose a unit with a current owner or resident assignment.',
  'maintenance.not_found': 'This request or photo is unavailable.',
  'maintenance.conflict': 'This request has changed. Refresh the list and review the latest status.',
  'maintenance.unavailable': 'Maintenance request details are temporarily unavailable.',
  'privacy_request.conflict': 'This request already exists or has been closed. Refresh to see its current status.',
  'privacy_request.not_found': 'This request could not be found.',
  'privacy_request.unavailable': 'Privacy request details are temporarily unavailable.',
  'privacy_request.export_unavailable': 'This data export is unavailable. Check the status and expiry in your request history.',
  'privacy_request.export_too_large': 'This export exceeds the in-app limit. Contact your association administrator for a copy.',
  'annual_reconciliation.invalid': 'Enter both funds, their balances, supporting records, and an explanation for any other movement.',
  'annual_reconciliation.unbalanced': 'The fund allocations or verified closing balances do not match recorded activity.',
  'annual_reconciliation.conflict': 'A reconciliation is already awaiting review or this revision has been decided. Refresh to see the current status.',
  'annual_reconciliation.ledger_changed': 'Recorded activity changed. Refresh the reconciliation and review the new amounts.',
  'annual_reconciliation.closed_year_required': 'Choose a completed calendar year to reconcile.',
  'annual_reconciliation.not_found': 'This reconciliation or signed export is unavailable.',
  'annual_package.invalid_pdf': 'Upload the verified financial statement and any separate supporting PDFs. Each file can be up to 5 MB.',
  'annual_package.stale': 'Prepare the package from the latest signed reconciliation that still matches recorded activity.',
  'annual_package.conflict': 'This package identifier already belongs to a different upload. Refresh the package history.',
  'annual_package.not_found': 'This annual statement package is unavailable.',
  'member_roster.invalid_certification': 'Enter the signers’ names and attach a signed PDF up to 5 MB.',
  'member_roster.reference_too_large': 'The roster reference exceeds the snapshot limit. You can still download the draft CSV.',
  'member_roster.not_found': 'This roster or its signed PDF is unavailable.',
  'member_roster.conflict': 'This roster is already recorded or the reference identifier has been used. Refresh the history.',
  'visitor_pass.invalid_details': 'Select a host unit and enter the visitor’s name.',
  'visitor_pass.invalid_window': 'Choose a visit window on one Philippine calendar day with an end time in the future.',
  'visitor_pass.unit_access_required': 'An eligible unit assignment must cover the full visit window.',
  'visitor_pass.not_found': 'This visitor pass is unavailable.',
  'visitor_pass.conflict': 'This pass cannot be changed. Refresh your visitor passes.',
  'visitor_pass.unavailable': 'Visitor passes are temporarily unavailable.',
  'gate.invalid_credential': 'Enter a six-digit code or scan a KomunidadPH visitor QR.',
  'gate.pass_unavailable': 'This pass is unavailable for entry. Check the code and visit window with the visitor.',
  'gate.exit_unavailable': 'This visit is unavailable for checkout. Refresh gate activity to see its current status.',
  'transparency.invalid_document': 'Enter a document title and category, and confirm board approval.',
  'transparency.invalid_pdf': 'Choose a PDF up to 5 MB.',
  'transparency.document_not_found': 'This document is no longer available.',
  'transparency.publication_conflict': 'This publication already exists or was withdrawn. Open a new publication to try again.',
  'report.invalid_exception_filters': 'Choose a valid exception type and chronological date range.',
  'plan.invalid_terms': 'Choose a 3, 6, or 12 month term.',
  'plan.insufficient_balance': 'The outstanding balance is too small for this installment term.',
  'plan.already_offered': 'This unit already has an offer or accepted plan.',
  'plan.terms_changed': 'The balance or terms changed. Ask for a new offer, or review the current terms if you are creating one.',
  'plan.request_conflict': 'This request was already used for different terms. Cancel and start a new offer.',
  'plan.owner_unavailable': 'A plan requires one eligible owner and owner billing for this unit.',
  'plan.owner_changed': 'The bill-to owner changed. Ask the association for updated terms.',
  'plan.offer_closed': 'This offer can no longer be changed. Refresh to see its status.',
  'plan.not_found': 'This payment plan could not be found.',
  'payment.request_id_required': 'Reopen the payment form and try again.',
  'payment.invalid_amount': 'Enter a valid payment amount above zero with up to two decimal places.',
  'payment.invalid_method': 'Choose cash or check.',
  'payment.invalid_invoice': 'Enter an invoice number of up to 80 characters on one line.',
  'payment.request_conflict': 'This payment request was already recorded with different details. Check the unit statement before submitting another payment.',
  'payment.invalid_reversal_reason': 'Enter a reason for the reversal using up to 240 characters on one line.',
  'payment.not_found': 'This payment could not be found for the selected unit.',
  'payment.already_reversed': 'This payment already has a reversal. Refresh the statement to see the entry.',
  'payment.reversal_before_payment': 'The reversal time precedes the payment. Refresh the statement and try again.',
  'deposit.invalid_details': 'Provide a valid amount, bank or provider, and deposit reference.',
  'deposit.invalid_proof': 'Choose a PNG or JPEG deposit slip up to 2 MB.',
  'deposit.invalid_reason': 'Enter a reason for rejection using up to 240 characters on one line.',
  'deposit.request_conflict': 'This submission already exists with different details. Check the deposit list before submitting again.',
  'deposit.not_found': 'This deposit could not be found.',
  'deposit.already_reviewed': 'A decision has already been recorded for this deposit.',
  'deposit.duplicate_reference': 'A deposit with this bank and reference has already been verified.',
  'deposit.invalid_statement': 'Enter a valid bank statement date and reference.',
  'deposit.statement_amount_mismatch': 'The bank statement amount must match this deposit.',
  'deposit.verified_required': 'Verify this deposit before reconciling or correcting it.',
  'deposit.corrected': 'A correction has already been posted for this deposit.',
  'deposit.already_reconciled': 'This deposit already has a different bank statement match.',
  'deposit.statement_already_matched': 'This bank statement line is already matched to another deposit.',
  'deposit.invalid_adjustment_date': 'The adjustment would precede an existing ledger entry.',
  'deposit.invalid_correction_reason': 'Enter a reason for the correction using up to 240 characters on one line.',
  'deposit.decision_required': 'Record a deposit decision before sending a notice.',
  'billing_contact.invalid_email': 'Enter a valid billing email address.',
  'billing_contact.invalid_code': 'Enter the latest code from your email. Codes expire after 15 minutes.',
  'billing_contact.email_unavailable': 'The billing mail relay is unavailable.',
}

export function describe(error: unknown) {
  if (error instanceof ApiError) {
    return messages[error.code] ?? (error.status === 401 ? 'Sign in to continue.'
      : error.status === 403 ? 'Your account does not have access to this action.'
      : 'The request could not be completed. Please try again.')
  }
  return 'The request could not be completed. Check your connection and try again.'
}

async function read<T>(response: Response): Promise<T> {
  if (!response.ok) {
    const problem = await response.json().catch(() => ({}))
    throw new ApiError(response.status, problem.code ?? '')
  }
  return response.status === 204 ? undefined as T : await response.json() as T
}

export const portfolioPath = '/associations/portfolio'
export const developerProjectsPath = '/developer/projects'
export const projectPath = (tenant: string) => '/associations/' + tenant + '/developer-project'

export async function get<T>(path: string): Promise<T> {
  return read<T>(await fetch('/api/v1' + path, { cache: 'no-store' }))
}

export function readBase64(file: File) {
  return new Promise<string>((resolve, reject) => {
    const reader = new FileReader()
    reader.onload = () => resolve(String(reader.result).split(',')[1])
    reader.onerror = () => reject(reader.error)
    reader.readAsDataURL(file)
  })
}

export async function post<T>(path: string, body: unknown, method: 'POST' | 'PUT' | 'DELETE' = 'POST'): Promise<T> {
  const { token } = await get<{ token: string }>('/auth/csrf')
  return read<T>(await fetch('/api/v1' + path, {
    method,
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token },
    body: JSON.stringify(body),
  }))
}

export async function postFile<T>(path: string, file: File, contentType: string): Promise<T> {
  const { token } = await get<{ token: string }>('/auth/csrf')
  return read<T>(await fetch('/api/v1' + path, {
    method: 'POST',
    headers: { 'Content-Type': contentType, 'X-CSRF-TOKEN': token },
    body: file,
  }))
}

export async function postForm(path: string, body: FormData) {
  const { token } = await get<{ token: string }>('/auth/csrf')
  await read(await fetch('/api/v1' + path, { method: 'POST', headers: { 'X-CSRF-TOKEN': token }, body }))
}

export async function downloadReport(path: string, filename?: string) {
  const { token } = await get<{ token: string }>('/auth/csrf')
  const response = await fetch('/api/v1' + path, { method: 'POST', headers: { 'X-CSRF-TOKEN': token } })
  await saveDownload(response, filename)
}

export async function downloadAttachment(path: string) {
  await saveDownload(await fetch('/api/v1' + path, { cache: 'no-store' }))
}

async function saveDownload(response: Response, filename?: string) {
  if (!response.ok) await read(response)
  const objectUrl = URL.createObjectURL(await response.blob())
  const link = document.createElement('a')
  link.href = objectUrl
  const attachment = response.headers.get('Content-Disposition')?.match(/;\s*filename=(?:"([^"]+)"|([^;]+))/i)
  link.download = filename ?? attachment?.[1] ?? attachment?.[2]?.trim() ?? 'report'
  document.body.append(link)
  link.click()
  link.remove()
  setTimeout(() => URL.revokeObjectURL(objectUrl), 1000)
}
