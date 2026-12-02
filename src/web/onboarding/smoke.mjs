import assert from 'node:assert/strict'
import { spawn } from 'node:child_process'
import { mkdir, readFile } from 'node:fs/promises'
import { resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { chromium } from 'playwright-core'
import jsQR from 'jsqr'
import QRCode from 'qrcode'

const publishDirectory = process.env.KOMUNIDAD_TEST_PUBLISH_DIR
const screenshotDirectory = process.env.KOMUNIDAD_SCREENSHOT_DIR
const api = publishDirectory ? resolve(publishDirectory) : fileURLToPath(new URL('../../Komunidad.Api/', import.meta.url))
const origin = 'http://127.0.0.1:55713'
const configuration = process.env.KOMUNIDAD_BUILD_CONFIGURATION ?? 'Debug'
const assembly = publishDirectory ? 'Komunidad.Api.dll' : 'bin/' + configuration + '/net10.0/Komunidad.Api.dll'
const serverArgs = [assembly, '--urls', origin]
if (process.env.KOMUNIDAD_TEST_WEBROOT) serverArgs.push('--webroot', process.env.KOMUNIDAD_TEST_WEBROOT)
const child = spawn('dotnet', serverArgs, {
  cwd: api, windowsHide: true, stdio: ['ignore', 'ignore', 'inherit'],
  env: {
    ...process.env,
    ASPNETCORE_ENVIRONMENT: publishDirectory || process.env.KOMUNIDAD_TEST_WEBROOT ? 'Production' : 'Development',
    ConnectionStrings__Komunidad: '',
  },
})
const association = '12345678-abcd-4321-abcd-123456789abc'
const invitation = '12345678-5432-4321-abcd-123456789abc'
const outgoingUserId = 'b2345678-abcd-4321-abcd-123456789abc'
const successorUserId = 'c2345678-abcd-4321-abcd-123456789abc'
const penaltyId = 'd2345678-abcd-4321-abcd-123456789abc'
const effectiveAt = new Date(Date.now() + 86400000).toISOString()
const token = 'a'.repeat(64)
const notice = { version: 'test-v1', hash: 'hash', text: 'Synthetic privacy notice.' }
let browser
try {
  for (let attempt = 0; ; attempt++) {
    if (child.exitCode !== null || attempt === 50) throw new Error('Could not start onboarding host.')
    if (await fetch(origin + '/health/live').then(response => response.ok).catch(() => false)) break
    await new Promise(resolve => setTimeout(resolve, 200))
  }

  browser = await chromium.launch(process.env.KOMUNIDAD_BROWSER_PATH
    ? { executablePath: process.env.KOMUNIDAD_BROWSER_PATH }
    : process.platform === 'win32' ? { channel: 'msedge' } : {})
  const page = await browser.newPage({ viewport: { width: 390, height: 844 } })
  if (screenshotDirectory) await mkdir(screenshotDirectory, { recursive: true })
  async function capture(name) {
    if (!screenshotDirectory) return
    await page.evaluate(() => document.fonts.ready)
    await page.screenshot({ path: resolve(screenshotDirectory, name + '.png'), animations: 'disabled' })
  }
  const errors = []
  page.on('pageerror', error => errors.push(error))
  const json = (route, value, status = 200) => route.fulfill({ status, json: value })
  const empty = route => route.fulfill({ status: 204 })
  let signedIn = false
  let completedMfa = false
  let acknowledged = false
  let issued = false
  let enrolled = false
  let recovered = false
  let handover
  let unit
  let importedUnit
  let unitGrant
  let location
  let property = { propertyNodeId: null, areaSqm: null, asOf: '2026-11-25',
    designatedTenantId: null, billTo: null, occupancies: { items: [], nextCursor: null } }
  let rateInputs = { duesClass: null, shareWeight: null }
  let space
  let settingsOfficer = false
  let auditOfficer = false
  let otherRole
  let sandboxAttempt
  let sandboxStatusReads = 0
  let complianceDeadline = { id: invitation, title: 'Security contract renewal', source: 'Contract', responsible: 'Board',
    dueOn: '2026-11-28', reminderDays: 7, completedAt: null, revision: 1, status: 'due_soon', reminderRole: null }
  let complianceContact = { verified: false, pending: false }
  const privacyRequests = []
  let maintenance
  const eligibleVendorId = 'dd6d16ed-0ff0-4001-8a70-d00000000001'
  const blockedVendorId = 'dd6d16ed-0ff0-4001-8a70-d00000000002'
  let vendorCards = [
    { id: eligibleVendorId, name: 'Synthetic Electric Works', service: 'Electrical', rating: 4.6, active: true,
      eligible: true, completedJobs: 0, revision: 0, documents: [
        { name: 'Operating permit', required: true, verified: true, expiresOn: '2026-12-15', status: 'Expiring' },
        { name: 'Business registration', required: true, verified: true, expiresOn: null, status: 'Current' },
      ] },
    { id: blockedVendorId, name: 'Synthetic Plumbing', service: 'Plumbing', rating: 4.2, active: true,
      eligible: false, completedJobs: 0, revision: 0, documents: [
        { name: 'Operating permit', required: true, verified: true, expiresOn: '2026-10-15', status: 'Expired' },
      ] },
  ]
  const maintenancePhoto = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jC7sAAAAASUVORK5CYII=', 'base64')
  let visitorPass
  let gateEntry
  let gateDate = '2026-11-28'
  const currentGateToken = 'syntheticGateToken000Q'
  const currentGatePass = { passId: invitation, visitorName: 'Synthetic Gate Guest', unitCode: 'A-12',
    startsAt: '2026-11-28T01:00:00Z', endsAt: '2026-11-28T09:00:00Z', entriesLeft: 1 }
  const visitorToken = 'syntheticVisitorPass01'
  let privacyContact = { verified: false, pending: false }
  let annualReconciliation
  let annualStatementPackage
  let capturedRoster
  const reconciliationLedger = { netCollectionsCentavos: 12500,
    expenses: [{ fund: 'Operating', category: 'Security', amountCentavos: 5500 }] }
  let announcements = [{ id: invitation, title: 'Pool maintenance', body: 'The pool will reopen at noon.',
    emergency: false, publishedAt: '2026-11-25T00:00:00Z' }]
  let publishedDocuments = [{ id: invitation, title: '2025 annual financial statement',
    category: 'FinancialStatement', publishedAt: '2026-11-25T00:00:00Z' }]
  const transparencyPdf = '%PDF-1.4\n% synthetic transparency PDF\n%%EOF\n'
  let openingBalance
  let billingRate
  let billingRun
  let penaltyRun
  let penaltyCredit
  let expense
  let budgetProposal
  let approvedBudget
  let statementSent = false
  let billingEmail = { verified: false, pending: false }
  let duesReversal
  let dispute
  let paymentPlan
  let officePayment
  let residentGrant
  let paymentReversal
  const depositProof = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aVTsAAAAASUVORK5CYII=', 'base64')
  let reviewedDeposit = { id: invitation, unitCode: 'A-12', amountCentavos: 725, bank: 'BPI', reference: 'BANK-01',
    submittedAt: '2026-11-25T00:00:00Z', status: 'Pending', rejectionReason: null }
  let ownerDeposit
  let membershipRevoked = false
  let settingProposal
  let permissionProposal
  const permissionKey = 'role_permissions.board_member.audit.read'
  let boundTenant
  const condo = 'f11a2613-dabb-4b34-be87-edba1038a9f6'
  const condoName = 'Synthetic condominium'
  let condoAcknowledged = false
  let condoRevoked = false
  const developerRows = [{ tenantId: '7dcdcd09-0ab4-4506-8577-dab7c621573a', name: 'Synthetic Greenfields', associationType: 'Hoa',
    canReadHandover: true,
    details: { town: 'Liloan', plannedUnits: 150, phases: 2, targetTurnover: '2028-06-30', stage: 'FirstMoveIns',
      revision: 0, registeredUnits: 12, recordedOccupancy: 4, collectionRate: 75, teamCount: 2 } }]
  let pendingProjectNotice
  const teamEmployee = '367fcfc6-b5a1-4bf4-9ec7-39850ae6d6bd'
  let teamInvitations = []
  const teamRevoked = new Set()
  let projectFinance = false
  let communityUpdates = false
  let mobilePending = false
  let mobileVerified = false
  let statementSmsEnabled = false
  let statementSmsBatch = 0
  let profileLoadFails = true
  let consentSaveFails = true
  let homeBalanceFails = true
  let residentHasHomeUnit = true
  let yearEndTemporaryError = true
  const inventoryLot = { unitId: '2c6d2340-e554-436e-a4cd-4660ba43215e', code: 'R-101',
    startsOn: '2026-11-01', soldOn: null, monthlyDuesCentavos: 60000, outstandingCentavos: 120000 }
  const inventoryUnclassified = { unitId: '39d23450-f654-446e-b4dd-5660ba44215e', code: 'R-102',
    startsOn: null, soldOn: null, monthlyDuesCentavos: null, outstandingCentavos: 0 }
  let inventoryPayment
  const buyerUnit = { unitId: '45d23450-f654-446e-b4dd-5660ba44215e', code: 'R-204', hasOwnerAccess: false }
  const buyerInviteId = '46d23450-f654-446e-b4dd-5660ba44215e'
  let buyerPending
  let boardReview
  const reviewHash = 'e'.repeat(64)
  const reviewAsOf = '2026-11-29T03:30:00Z'
  const mockBoardCutoff = '2029-04-01T16:00:00Z'
  await page.route('**/api/v1/**', async route => {
    const path = new URL(route.request().url()).pathname.split('/api/v1')[1]
    const currentProject = developerRows.find(project => path.startsWith('/associations/' + project.tenantId + '/'))
    if (path === '/association-context') return boundTenant ? json(route, { tenantId: boundTenant }) : empty(route)
    if (path === '/auth/csrf') return json(route, { token: 'test-csrf' })
    if (path === '/privacy-notice') return json(route, notice)
    if (path === '/auth/me') {
      return signedIn ? json(route, { completedMfa }) : json(route, { code: 'auth.required' }, 401)
    }
    if (route.request().method() !== 'GET') assert.equal(route.request().headers()['x-csrf-token'], 'test-csrf')
    if (path === '/auth/login') {
      signedIn = true
      return empty(route)
    }
    if (path === '/auth/recovery/mfa') {
      assert.deepEqual(route.request().postDataJSON(), {
        username: 'test-member', code: 'b'.repeat(64), password: 'Synthetic-Password-29!',
      })
      recovered = true
      return empty(route)
    }
    if (path === '/auth/mfa/setup') return json(route, { sharedKey: 'TESTSETUPKEY', issuer: 'KomunidadPH' })
    if (path === '/auth/mfa/enable') {
      completedMfa = true
      return empty(route)
    }
    if (path.endsWith('/privacy-notice/acknowledge')) {
      assert.deepEqual(route.request().postDataJSON(), { version: notice.version, hash: notice.hash })
      if (currentProject && currentProject.tenantId === pendingProjectNotice) pendingProjectNotice = undefined
      else if (path.startsWith('/associations/' + condo + '/')) condoAcknowledged = true
      else acknowledged = true
      return empty(route)
    }
    if (path === '/developer/projects') {
      const lead = otherRole === 'DeveloperRepresentative'
      assert.ok(lead || otherRole === 'DeveloperCustomerCare')
      assert.equal(boundTenant, undefined)
      return json(route, { asOf: '2026-11-28', canManageTeam: lead,
        sources: lead ? [{ tenantId: association, name: 'Synthetic association', requiresNotice: false }] : [],
        projects: lead ? developerRows.map(project => project.tenantId === pendingProjectNotice ? { ...project, details: null } : project)
          : developerRows.filter(project => !teamRevoked.has(project.tenantId)).map(project => ({
            ...project, canReadHandover: false, details: { ...project.details, canEdit: false, canReadCollections: false, collectionRate: null },
          })) })
    }
    if (path === '/developer/team') {
      assert.equal(otherRole, 'DeveloperRepresentative')
      return json(route, { projects: developerRows.map(project => ({
        tenantId: project.tenantId, name: project.name, requiresNotice: false,
        assignments: [{ userId: outgoingUserId, username: 'project-lead', role: 'DeveloperRepresentative', status: 'Active',
          endsAt: '2027-01-01T08:00:00Z' }, { userId: teamEmployee, username: 'project-staff', role: 'DeveloperCustomerCare',
          status: teamRevoked.has(project.tenantId) ? 'Revoked' : 'Active', endsAt: '2027-01-01T08:00:00Z' }],
        invitations: teamInvitations.filter(invite => invite.tenantId === project.tenantId),
      })) })
    }
    if (path === '/developer/team/invitations') {
      assert.equal(otherRole, 'DeveloperRepresentative')
      const body = route.request().postDataJSON()
      assert.deepEqual(body, { username: 'project-accountant', role: 'DeveloperAccounting',
        projects: developerRows.map(project => project.tenantId) })
      teamInvitations = developerRows.map((project, index) => ({ tenantId: project.tenantId, id: index === 0 ? invitation : penaltyId,
        username: body.username, role: body.role, expiresAt: '2026-11-30T09:00:00Z', projectName: project.name }))
      return json(route, teamInvitations.map(invite => ({ ...invite, token: 'd'.repeat(64) })), 201)
    }
    if (currentProject && path.endsWith('/memberships/' + teamEmployee + '/DeveloperCustomerCare/revoke')) {
      assert.equal(otherRole, 'DeveloperRepresentative')
      assert.deepEqual(route.request().postDataJSON(), { reason: 'access_revoked' })
      teamRevoked.add(currentProject.tenantId)
      return empty(route)
    }
    if (currentProject && path.endsWith('/invitations/' + buyerInviteId + '/revoke')) {
      assert.equal(otherRole, 'DeveloperRepresentative')
      assert.equal(currentProject.name, 'Synthetic Riverside')
      buyerPending = undefined
      return empty(route)
    }
    if (currentProject && path.endsWith('/invitations/' + invitation + '/revoke')) {
      assert.equal(otherRole, 'DeveloperRepresentative')
      teamInvitations = teamInvitations.filter(item => item.id !== invitation)
      return empty(route)
    }
    if (path === '/associations/' + association + '/developer-project' && route.request().method() === 'POST') {
      assert.equal(otherRole, 'DeveloperRepresentative')
      const draft = route.request().postDataJSON()
      assert.deepEqual(draft, { id: draft.id, name: 'Synthetic Riverside', town: 'Mandaue', template: 'Condominium',
        plannedUnits: 180, phases: 3, targetTurnover: '2029-03-31' })
      pendingProjectNotice = draft.id
      developerRows.push({ tenantId: draft.id, name: draft.name, associationType: 'Condominium', canReadHandover: true, details:
        { town: draft.town, plannedUnits: draft.plannedUnits, phases: draft.phases, targetTurnover: draft.targetTurnover,
          stage: 'Selling', revision: 0, registeredUnits: 0, recordedOccupancy: 0, collectionRate: null, teamCount: 1 } })
      return empty(route)
    }
    if (currentProject && path.endsWith('/developer-project/buyer-invitations')) {
      assert.equal(otherRole, 'DeveloperRepresentative')
      if (route.request().method() === 'POST') {
        assert.equal(currentProject.name, 'Synthetic Riverside')
        const fields = route.request().postDataJSON()
        assert.equal(fields.unitId, buyerUnit.unitId)
        assert.equal(fields.username, 'synthetic-buyer')
        assert.ok(fields.email === null || fields.email === 'buyer@example.test')
        buyerPending = { id: buyerInviteId, username: fields.username, expiresAt: '2026-11-30T09:00:00Z' }
        const receipt = { id: buyerInviteId, tenantId: currentProject.tenantId, expiresAt: buyerPending.expiresAt }
        return json(route, fields.email ? { ...receipt, delivery: 'submitted' } : { ...receipt, token: 'c'.repeat(64) }, 201)
      }
      const search = new URL(route.request().url()).searchParams.get('search')
      const available = currentProject.name === 'Synthetic Riverside' && (!search || buyerUnit.code.includes(search))
      return json(route, { items: available ? [{ ...buyerUnit, pending: buyerPending ?? null }] : [], nextCursor: null, canEmail: true })
    }
    if (currentProject && path.includes('/developer-project/inventory')) {
      const treasury = otherRole === 'Treasurer'
      const lead = otherRole === 'DeveloperRepresentative'
      assert.ok(treasury || lead)
      if (path.endsWith('/reverse')) {
        assert.ok(treasury)
        assert.deepEqual(route.request().postDataJSON(), { reason: 'Returned check' })
        inventoryPayment.reversed = true
        inventoryLot.outstandingCentavos += inventoryPayment.amountCentavos
        return json(route, inventoryPayment)
      }
      if (path.endsWith('/payments')) {
        if (route.request().method() === 'POST') {
          assert.ok(treasury)
          const draft = route.request().postDataJSON()
          assert.equal(draft.amountCentavos, 45000)
          inventoryPayment = { id: draft.requestId, amountCentavos: draft.amountCentavos, method: draft.method,
            invoiceNumber: draft.invoiceNumber, receivedOn: '2026-11-28', reversed: false }
          inventoryLot.outstandingCentavos -= draft.amountCentavos
          return json(route, inventoryPayment)
        }
        return json(route, inventoryPayment ? [inventoryPayment] : [])
      }
      if (route.request().method() === 'PUT') {
        assert.ok(lead)
        const draft = route.request().postDataJSON()
        assert.ok(path.endsWith('/' + inventoryUnclassified.unitId))
        assert.deepEqual(draft, { startsOn: '2026-11-28', soldOn: null })
        inventoryUnclassified.startsOn = draft.startsOn
        return empty(route)
      }
      const hasUnits = currentProject.name === 'Synthetic Riverside'
      return json(route, { projectName: currentProject.name, asOf: '2026-11-28', unsoldUnits: hasUnits ? inventoryUnclassified.startsOn ? 2 : 1 : 0,
        soldUnits: 0, unclassifiedUnits: hasUnits && !inventoryUnclassified.startsOn ? 1 : 0, monthlyDuesCentavos: hasUnits ? 60000 : 0,
        outstandingCentavos: hasUnits ? inventoryLot.outstandingCentavos : 0, hasPostedDues: hasUnits, canEdit: lead,
        canPostPayment: treasury, canReversePayment: treasury, units: hasUnits ? [inventoryLot, inventoryUnclassified] : [], nextCursor: null })
    }
    if (currentProject && path.includes('/developer-project/handover/reviews')) {
      assert.ok(['AssociationAdmin', 'BoardMember', 'Treasurer'].includes(otherRole))
      if (path.endsWith('/download')) {
        return route.fulfill({ status: 200, body: Buffer.from('504b0506000000000000000000000000000000000000', 'hex'),
          headers: { 'Content-Type': 'application/zip', 'Content-Disposition': 'attachment; filename="handover-board-smoke.zip"' } })
      }
      if (path.endsWith('/certification')) {
        assert.equal(otherRole, 'AssociationAdmin')
        const plan = route.request().postDataJSON()
        assert.deepEqual(plan, { presidentId: outgoingUserId, treasurerId: successorUserId,
          boardResolution: 'Synthetic board resolution 42', approvedOn: '2029-04-02' })
        Object.assign(boardReview, plan)
        return empty(route)
      }
      if (path.endsWith('/sign')) {
        assert.deepEqual(route.request().postDataJSON(), { archiveSha256: reviewHash })
        if (otherRole === 'BoardMember') boardReview.presidentSignedAt = reviewAsOf
        else {
          assert.equal(otherRole, 'Treasurer')
          assert.ok(boardReview.presidentSignedAt)
          boardReview.treasurerSignedAt = reviewAsOf
          boardReview.cutoffAt = mockBoardCutoff
        }
        return empty(route)
      }
      if (route.request().method() === 'POST') {
        assert.equal(otherRole, 'Treasurer')
        currentProject.details.readiness = 100
        boardReview = { id: route.request().postDataJSON().id, preparedAt: reviewAsOf, snapshotAt: reviewAsOf,
          archiveSha256: reviewHash, readiness: 100, openItems: 0 }
        return empty(route)
      }
      return json(route, { canPin: otherRole !== 'AssociationAdmin' && !boardReview?.cutoffAt, canDownload: otherRole !== 'AssociationAdmin',
        canCertify: otherRole === 'AssociationAdmin' && Boolean(boardReview) && !boardReview.approvedOn,
        signAs: boardReview?.approvedOn && (otherRole === 'BoardMember' && !boardReview.presidentSignedAt ? 'President'
          : otherRole === 'Treasurer' && !boardReview.treasurerSignedAt ? 'Treasurer' : null),
        asOf: reviewAsOf, items: boardReview ? [boardReview] : [], nextCursor: null })
    }
    if (currentProject && path.includes('/developer-project/handover')) {
      const board = ['AssociationAdmin', 'BoardMember', 'Treasurer'].includes(otherRole)
      assert.ok(board || otherRole === 'DeveloperRepresentative')
      if (path.endsWith('/export')) {
        assert.equal(route.request().method(), 'POST')
        return route.fulfill({ status: 200, body: Buffer.from('504b0506000000000000000000000000000000000000', 'hex'),
          headers: { 'Content-Type': 'application/zip', 'Content-Disposition': 'attachment; filename="handover-smoke.zip"' } })
      }
      const readiness = currentProject.details.readiness ?? 0
      const openItems = readiness === 100 ? [] : ['ReconciledRecords', 'Registration', 'Bylaws', 'UnsoldDues', 'Election', 'Banking', 'OpenWork',
        'CommonAreas', 'VendorContracts'].filter(requirement => requirement !== 'ReconciledRecords' || readiness === 0)
      return json(route, { projectName: currentProject.name, asOf: '2026-11-29T03:30:00Z', targetTurnover: currentProject.details.targetTurnover,
        stage: currentProject.details.stage, readiness, canExport: true, canReviewPackage: board,
        approvedCutoffAt: boardReview?.cutoffAt,
        counts: { ledgerEntries: board ? 34 : null, developerAllocations: board ? 6 : null, units: currentProject.name === 'Synthetic Riverside' ? 2 : 12,
          ownershipRecords: board ? null : 1, accessAssignments: board ? null : 1, documents: board ? 2 : null, auditEvents: null, openItems: openItems.length },
        openItems })
    }
    if (currentProject && path.includes('/developer-project/readiness')) {
      const canEdit = otherRole === 'DeveloperRepresentative'
      if (!canEdit && teamRevoked.has(currentProject.tenantId)) {
        return json(route, { code: 'tenant.access_denied' }, 403)
      }
      if (route.request().method() === 'PUT') {
        assert.equal(canEdit, true)
        assert.ok(path.endsWith('/ReconciledRecords'))
        assert.deepEqual(route.request().postDataJSON(), { completed: true, evidence: 'Synthetic reconciliation packet 42', revision: 0 })
        currentProject.details.readiness = 11
        return empty(route)
      }
      const completion = currentProject.details.readiness ?? 0
      const daysToTurnover = Math.max(0, (Date.parse(currentProject.details.targetTurnover) - Date.parse('2026-11-28')) / 86_400_000)
      return json(route, { projectName: currentProject.name, targetTurnover: currentProject.details.targetTurnover,
        daysToTurnover, turnedOver: false, completion, canEdit,
        items: ['ReconciledRecords', 'Registration', 'Bylaws', 'UnsoldDues', 'Election', 'Banking', 'OpenWork', 'CommonAreas',
          'VendorContracts'].map(requirement => {
          const completed = requirement === 'ReconciledRecords' && completion > 0
          return { requirement, completed, evidence: completed ? 'Synthetic reconciliation packet 42' : null,
            revision: completed ? 1 : 0, updatedAt: completed ? '2026-11-28T08:30:00Z' : null, tracksDues: requirement === 'UnsoldDues' }
        }) })
    }
    if (currentProject && path.endsWith('/developer-project')) {
      if (route.request().method() === 'PUT') {
        assert.equal(otherRole, 'DeveloperRepresentative')
        const draft = route.request().postDataJSON()
        assert.deepEqual(draft, { id: currentProject.tenantId, name: currentProject.name, town: 'Mandaue',
          plannedUnits: 185, phases: 3, targetTurnover: '2029-03-31', stage: 'FirstMoveIns', revision: 0 })
        currentProject.details = { ...currentProject.details, plannedUnits: draft.plannedUnits, stage: draft.stage, revision: 1 }
        return empty(route)
      }
      const lead = otherRole === 'DeveloperRepresentative'
      const members = [{ username: 'project-lead', roles: ['DeveloperRepresentative'] }]
      if ((currentProject.details.teamCount > 1 || teamInvitations.length > 0) && !teamRevoked.has(currentProject.tenantId)) {
        members.push({ username: 'project-staff', roles: ['DeveloperCustomerCare'] })
      }
      return json(route, { ...currentProject, assignedTeam: lead ? members : null,
        details: { readiness: 0, ...currentProject.details, teamCount: members.length, canEdit: lead, canReadCollections: lead } })
    }
    if (path === '/associations/portfolio') {
      assert.equal(otherRole, 'PropertyManager')
      assert.equal(boundTenant, undefined)
      const associations = [{ tenantId: association, name: 'Synthetic association', associationType: 'Hoa', metrics: {
        units: 150, assessedUnits: 100, fullyPaidUnits: 82, monthlyCollectionsCentavos: 1_270_000, receivableCentavos: 2_835_000,
        openRequests: 3, nextDeadline: { title: 'Annual filing', dueOn: '2026-12-08' },
      } }]
      if (!condoRevoked) associations.push({ tenantId: condo, name: condoName, associationType: 'Condominium', metrics: condoAcknowledged ? {
        units: 420, assessedUnits: 350, fullyPaidUnits: 332, monthlyCollectionsCentavos: 8_941_500, receivableCentavos: 6_220_000,
        openRequests: 0, nextDeadline: null,
      } : null })
      return json(route, { asOf: '2026-11-28', associations })
    }
    if (path.endsWith('/workspace')) {
      const condominium = path === '/associations/' + condo + '/workspace'
      assert.ok(currentProject || condominium || path === '/associations/' + association + '/workspace')
      if (condominium && condoRevoked) return json(route, { code: 'tenant.access_denied' }, 403)
      if (currentProject && otherRole === 'DeveloperCustomerCare' && teamRevoked.has(currentProject.tenantId)) {
        return json(route, { code: 'tenant.access_denied' }, 403)
      }
      if (currentProject ? currentProject.tenantId === pendingProjectNotice : condominium ? !condoAcknowledged : !acknowledged) {
        return json(route, { code: 'privacy.acknowledgment_required' }, 403)
      }
      const manager = otherRole ? otherRole === 'PropertyManager' : !settingsOfficer && !auditOfficer
      const developerLead = Boolean(currentProject && otherRole === 'DeveloperRepresentative')
      const treasury = otherRole === 'Treasurer' || developerLead && projectFinance
      return json(route, { name: currentProject?.name ?? (condominium ? condoName : 'Synthetic association'),
        associationType: currentProject?.associationType ?? (condominium ? 'Condominium' : 'Hoa'), hasDeveloperProject: Boolean(currentProject),
        canReadDeveloperHandover: Boolean(currentProject) && ['DeveloperRepresentative', 'AssociationAdmin', 'BoardMember', 'Treasurer'].includes(otherRole),
        roles: developerLead && projectFinance ? ['DeveloperRepresentative', 'Treasurer']
          : [otherRole ?? (auditOfficer ? 'AuditCommittee' : settingsOfficer ? 'BoardMember' : 'AssociationAdmin')],
        canManageMembers: manager || developerLead, canManageUnits: manager || developerLead, canManageTurnover: manager && !otherRole,
        canReadSettings: otherRole ? manager || developerLead || otherRole === 'BoardMember' : !auditOfficer,
        canApproveSettings: otherRole === 'BoardMember' || !otherRole && !auditOfficer,
        canReadOpeningBalances: manager || otherRole === 'Treasurer', canSignOffOpeningBalances: otherRole === 'Treasurer',
        canReadBillingRates: manager || settingsOfficer || otherRole === 'Treasurer',
        canProposeBillingRates: manager || otherRole === 'Treasurer',
        canPostBillingRuns: otherRole === 'Treasurer',
        canPostOfficePayments: treasury || otherRole === 'PropertyManager',
        canReviewChargeDisputes: otherRole === 'Treasurer' || otherRole === 'BoardMember' || settingsOfficer,
        canManagePaymentPlans: otherRole === 'Treasurer' || otherRole === 'PropertyManager',
        canReadExpenses: treasury || otherRole === 'BoardMember' || settingsOfficer,
        canReadBudgets: otherRole === 'Treasurer' || otherRole === 'BoardMember' || settingsOfficer || auditOfficer,
        canReadFinanceReports: treasury || otherRole === 'BoardMember' || !otherRole && auditOfficer,
        canReadTransparency: !otherRole || ['Owner', 'Treasurer', 'BoardMember'].includes(otherRole),
        canReadCompliance: otherRole ? ['Treasurer', 'BoardMember', 'PropertyManager'].includes(otherRole) : !auditOfficer,
        canManageCompliance: otherRole ? ['BoardMember', 'PropertyManager'].includes(otherRole) : !auditOfficer,
        canReadAnnouncements: otherRole ? ['Treasurer', 'BoardMember', 'PropertyManager', 'Owner', 'Resident'].includes(otherRole) : !auditOfficer,
        canPublishAnnouncements: otherRole ? ['Treasurer', 'BoardMember'].includes(otherRole) : !auditOfficer,
        canSubmitPrivacyRequests: otherRole === 'Owner' || otherRole === 'Resident',
        canManageVisitorPasses: otherRole === 'Owner' || otherRole === 'Resident',
        canOperateGate: otherRole === 'Guard',
        canSubmitMaintenance: otherRole === 'Owner' || otherRole === 'Resident',
        canReviewMaintenance: otherRole ? ['AssociationAdmin', 'PropertyManager', 'BuildingAdministrator', 'AdminStaff'].includes(otherRole)
          : !auditOfficer && !settingsOfficer,
        canReadVendors: otherRole ? ['AssociationAdmin', 'PropertyManager', 'BuildingAdministrator', 'AdminStaff', 'Treasurer'].includes(otherRole)
          : !auditOfficer && !settingsOfficer,
        canReviewPrivacyRequests: otherRole === 'AssociationAdmin' || !otherRole && !auditOfficer && !settingsOfficer,
        canReadFinanceDashboard: treasury || otherRole === 'PropertyManager' || (!otherRole && !auditOfficer),
        canReadUnitStatements: manager || treasury || otherRole === 'Owner' ||
          (otherRole === 'Resident' && Boolean(property.billTo?.residentGrantId)),
        canReadAudit: !otherRole && !settingsOfficer,
        userId: outgoingUserId, manageableRoles: ['Owner'] })
    }
    if (path.endsWith('/maintenance')) {
      assert.equal(otherRole, 'Owner')
      if (route.request().method() === 'POST') {
        const { id, unitId, category, title, details, photo } = route.request().postDataJSON()
        assert.equal(unitId, association)
        assert.equal(category, 'Streetlights')
        assert.equal(title, 'Streetlight out near the entrance')
        assert.equal(details, 'The light beside the pedestrian gate is out.')
        assert.equal(photo, maintenancePhoto.toString('base64'))
        maintenance = { id, unitCode: 'A-12', category, title, details, requestedAt: '2026-11-28T03:00:00Z',
          status: 'New', assigneeId: null, assigneeName: null, hasPhoto: true, revision: 0, vendorId: null }
        return empty(route)
      }
      return json(route, { items: maintenance ? [{ ...maintenance, assigneeId: null, vendorId: null,
        assigneeName: maintenance.assigneeId ? 'Association staff' : maintenance.assigneeName }] : [], nextCursor: null,
        units: [{ id: association, label: 'A-12' }], staff: [], vendors: [] })
    }
    if (path.endsWith('/maintenance/review')) {
      assert.equal(otherRole, 'PropertyManager')
      const openOnly = new URL(route.request().url()).searchParams.get('openOnly') !== 'false'
      return json(route, { items: maintenance && (!openOnly || maintenance.status !== 'Resolved') ? [maintenance] : [],
        nextCursor: null, units: [], staff: [{ id: successorUserId, label: 'maintenance-staff' }],
        vendors: vendorCards.filter(vendor => vendor.eligible).map(vendor => ({ id: vendor.id, label: vendor.name })) })
    }
    if (path.endsWith('/maintenance/review/' + maintenance?.id)) {
      assert.equal(otherRole, 'PropertyManager')
      const body = route.request().postDataJSON()
      const starting = maintenance.revision === 0
      assert.deepEqual(body, { status: starting ? 'InProgress' : 'Resolved',
        assigneeId: starting ? successorUserId : null, vendorId: starting ? null : eligibleVendorId, revision: maintenance.revision })
      maintenance = { ...maintenance, ...body, assigneeName: starting ? 'maintenance-staff' : vendorCards[0].name,
        revision: body.revision + 1 }
      if (!starting) vendorCards[0] = { ...vendorCards[0], completedJobs: 1 }
      return empty(route)
    }
    if (path.endsWith('/maintenance/review/' + maintenance?.id + '/photo')) {
      assert.equal(otherRole, 'PropertyManager')
      return route.fulfill({ body: maintenancePhoto, contentType: 'image/png',
        headers: { 'Content-Disposition': 'attachment; filename=maintenance-photo.png' } })
    }
    if (path.endsWith('/vendors')) {
      assert.ok(otherRole === 'PropertyManager' || otherRole === 'Treasurer')
      return json(route, { items: vendorCards, nextCursor: null })
    }
    if (path.endsWith('/vendors/' + eligibleVendorId)) {
      assert.equal(otherRole, 'PropertyManager')
      assert.equal(route.request().method(), 'PUT')
      const body = route.request().postDataJSON()
      assert.equal(body.rating, 4.7)
      assert.equal(body.revision, 0)
      assert.deepEqual(body.documents, vendorCards[0].documents.map(({ status, ...document }) => document))
      vendorCards = [{ ...vendorCards[0], rating: 4.7, revision: 1 }, vendorCards[1]]
      return empty(route)
    }
    if (path.endsWith('/finance-dashboard')) {
      return json(route, { asOf: '2026-11-25', assessedUnits: 4, fullyPaidUnits: 3,
        receivableCentavos: 35000, delinquentUnits: 1, pendingDeposits: 1,
        collections: Array.from({ length: 12 }, (_, index) => ({
          month: new Date(Date.UTC(2025, 11 + index, 1)).toISOString().slice(0, 10),
          amountCentavos: index === 10 ? -250 : index === 11 ? 12500 : 0,
        })) })
    }
    if (path.endsWith('/transparency/summary')) {
      assert.ok(otherRole === 'Owner' || otherRole === 'BoardMember')
      return json(route, { asOf: '2026-11-25', netCollectionsCentavos: 12500, approvedExpensesCentavos: 5500,
        receivablesCentavos: 35000, assessedUnits: 4, fullyPaidUnits: 3,
        expenses: [{ category: 'Security', amountCentavos: 4400 }, { category: 'Garbage collection', amountCentavos: 1100 }] })
    }
    if (path.endsWith('/transparency/documents')) {
      if (route.request().method() === 'GET') return json(route, { items: publishedDocuments, nextCursor: null })
      assert.equal(otherRole, 'BoardMember')
      const { id, title, category, pdf, confirmed } = route.request().postDataJSON()
      assert.equal(confirmed, true)
      assert.equal(Buffer.from(pdf, 'base64').toString(), transparencyPdf)
      publishedDocuments.unshift({ id, title, category, publishedAt: '2026-11-25T00:00:00Z' })
      return empty(route)
    }
    if (path.includes('/transparency/documents/') && path.endsWith('/withdraw')) {
      assert.equal(otherRole, 'BoardMember')
      const id = path.split('/').at(-2)
      publishedDocuments = publishedDocuments.filter(item => item.id !== id)
      return empty(route)
    }
    if (path.includes('/transparency/documents/') && path.endsWith('/pdf')) {
      assert.equal(otherRole, 'Owner')
      return route.fulfill({ headers: { 'Content-Type': 'application/pdf',
        'Content-Disposition': 'attachment; filename="annual-financial-statement.pdf"' }, body: transparencyPdf })
    }
    if (path.endsWith('/compliance')) {
      if (route.request().method() === 'PUT') {
        assert.equal(otherRole, 'BoardMember')
        const { completed, ...fields } = route.request().postDataJSON()
        assert.equal(fields.revision, fields.id === complianceDeadline.id ? complianceDeadline.revision : 0)
        complianceDeadline = { ...fields, revision: fields.revision + 1,
          completedAt: completed ? '2026-11-25T00:00:00Z' : null, status: completed ? 'completed' : 'due_soon' }
        return json(route, complianceDeadline)
      }
      const reminders = new URL(route.request().url()).searchParams.get('remindersOnly') === 'true'
      return json(route, { asOf: '2026-11-25', items: reminders && complianceDeadline.completedAt ? [] : [complianceDeadline] })
    }
    if (path.endsWith('/compliance/email-contact')) return json(route, complianceContact)
    if (path.endsWith('/compliance/email-contact/verify')) {
      assert.deepEqual(route.request().postDataJSON(), { email: 'officer@example.test' })
      complianceContact = { verified: false, pending: true }
      return json(route, { submitted: true })
    }
    if (path.endsWith('/compliance/email-contact/confirm')) {
      assert.deepEqual(route.request().postDataJSON(), { code: 'C'.repeat(32) })
      complianceContact = { verified: true, pending: false }
      return empty(route)
    }
    if (path.endsWith('/announcements')) {
      if (route.request().method() === 'GET') return json(route, { items: announcements, nextCursor: null })
      assert.equal(otherRole, 'BoardMember')
      const { id, title, body, emergency, emergencyConfirmed } = route.request().postDataJSON()
      assert.equal(emergencyConfirmed, emergency)
      announcements.unshift({ id, title, body, emergency, publishedAt: '2026-11-25T02:00:00Z' })
      return empty(route)
    }
    if (path.includes('/announcements/') && path.endsWith('/email')) {
      assert.equal(otherRole, 'BoardMember')
      const item = announcements.find(notice => notice.id === path.split('/').at(-2))
      assert.equal(item?.title, 'Water service interruption')
      const sending = route.request().method() === 'POST'
      return json(route, { submitted: sending ? 1 : 0, unconfirmed: 0, pending: 0,
        awaitingVerifiedEmail: 1, remaining: sending ? 0 : 1 })
    }
    if (path.includes('/announcements/') && path.endsWith('/sms')) {
      assert.equal(otherRole, 'BoardMember')
      const item = announcements.find(notice => notice.id === path.split('/').at(-2))
      assert.ok(item)
      if (route.request().method() === 'POST') {
        assert.equal(item.emergency, true)
        item.smsSent = true
      }
      return json(route, { submitted: item.smsSent ? 2 : 0, unconfirmed: 0, skipped: 0, pending: 0,
        remaining: item.emergency && !item.smsSent ? 2 : 0, gatewayAvailable: item.emergency })
    }
    if (path.endsWith('/gate/entries')) {
      assert.equal(otherRole, 'Guard')
      if (route.request().method() === 'GET') return json(route, {
        date: gateDate, items: gateEntry?.enteredAt.startsWith(gateDate) ? [gateEntry] : [], nextCursor: null })
      const entry = route.request().postDataJSON()
      assert.equal(entry.passId, currentGatePass.passId)
      assert.equal(entry.credential, currentGateToken)
      assert.match(entry.operationId, /^[a-f0-9-]{36}$/)
      gateEntry = { passId: entry.passId, visitorName: currentGatePass.visitorName, unitCode: 'A-12', enteredAt: '2026-11-28T03:00:00Z', exitedAt: null }
      return json(route, gateEntry)
    }
    if (path.endsWith('/gate/inside') || path.endsWith('/gate/exits')) {
      assert.equal(otherRole, 'Guard')
      const include = path.endsWith('/inside') ? gateEntry && !gateEntry.exitedAt : gateEntry?.exitedAt?.startsWith(gateDate)
      return json(route, { date: gateDate, items: include ? [gateEntry] : [], nextCursor: null })
    }
    if (path.endsWith('/gate/entries/' + currentGatePass.passId + '/exit')) {
      assert.equal(otherRole, 'Guard')
      assert.match(route.request().postDataJSON().operationId, /^[a-f0-9-]{36}$/)
      assert.ok(gateEntry && !gateEntry.exitedAt)
      gateEntry = { ...gateEntry, exitedAt: '2026-11-29T00:05:00Z' }
      return json(route, gateEntry)
    }
    if (path.endsWith('/gate/validate')) {
      assert.equal(otherRole, 'Guard')
      const { credential } = route.request().postDataJSON()
      if (gateEntry || !['319551', currentGateToken].includes(credential)) return json(route, { code: 'gate.pass_unavailable' }, 409)
      return json(route, currentGatePass)
    }
    if (path.includes('/visitor-passes')) {
      assert.equal(otherRole, 'Owner')
      if (path.endsWith('/visitor-passes')) {
        if (route.request().method() === 'GET') {
          return json(route, { units: [{ id: association, code: 'A-12' }], items: visitorPass ? [visitorPass] : [], nextCursor: null })
        }
        const draft = route.request().postDataJSON()
        assert.equal(draft.unitId, association)
        assert.equal(draft.visitorName, 'Synthetic Guest')
        assert.match(draft.startsAt, /T01:00:00.000Z$/)
        assert.match(draft.endsAt, /T05:30:00.000Z$/)
        visitorPass = { ...draft, unitCode: 'A-12', revokedAt: null, code: '048152' }
        return json(route, { token: visitorToken })
      }
      assert.equal(path.split('/').at(-2), visitorPass.id)
      assert.ok(path.endsWith('/revoke'))
      Object.assign(visitorPass, { revokedAt: new Date().toISOString(), code: null })
      return empty(route)
    }
    if (path.endsWith('/units/resident-home')) {
      assert.ok(otherRole === 'Owner' || otherRole === 'Resident')
      const after = new URL(route.request().url()).searchParams.get('after')
      return json(route, { items: after ? [importedUnit] : otherRole === 'Resident' && !residentHasHomeUnit ? [] : [unit],
        nextCursor: otherRole === 'Owner' && !after ? 1 : null })
    }
    if (path.endsWith('/resident-home')) {
      assert.ok(otherRole === 'Owner' || otherRole === 'Resident')
      if (path === '/associations/' + association + '/units/' + importedUnit.id + '/resident-home') {
        return json(route, { asOf: '2026-11-25', balanceCentavos: -250, netDuesCentavos: 0,
          netPenaltyCentavos: 0, openDisputes: 0, canSubmitBankDeposit: true, leaseStartsOn: null })
      }
      assert.equal(path, '/associations/' + association + '/units/' + unit.id + '/resident-home')
      if (otherRole === 'Owner' && homeBalanceFails) {
        homeBalanceFails = false
        return json(route, { code: 'temporary_error' }, 503)
      }
      return json(route, { asOf: '2026-11-25', balanceCentavos: 48250, netDuesCentavos: 75000, netPenaltyCentavos: 3000,
        openDisputes: Number(otherRole === 'Owner' && dispute?.status === 'Open'), canSubmitBankDeposit: true,
        leaseStartsOn: otherRole === 'Resident' ? '2026-11-01' : null })
    }
    if (path.endsWith('/checkout/review')) {
      assert.equal(otherRole, 'Owner')
      assert.equal(path, '/associations/' + association + '/units/' + unit.id + '/checkout/review')
      const amount = Number(new URL(route.request().url()).searchParams.get('amountCentavos') ?? 48250)
      if (amount < 1 || amount > 48250) return json(route, { code: 'checkout.invalid_amount' }, 400)
      return json(route, { association: 'Synthetic association', unitCode: 'A-12', asOf: '2026-11-25', balanceCentavos: 48250,
        amountCentavos: amount, feeScheduleVersion: 'test-schedule', sandboxAvailable: true, methods: [
          { method: 'qrph', feeCentavos: 450, totalCentavos: amount + 450 },
          { method: 'paymaya', feeCentavos: 625, totalCentavos: amount + 625 },
        ] })
    }
    if (path.endsWith('/checkout/sandbox')) {
      assert.equal(otherRole, 'Owner')
      assert.equal(path, '/associations/' + association + '/units/' + unit.id + '/checkout/sandbox')
      assert.equal(route.request().method(), 'POST')
      const { id, ...quote } = route.request().postDataJSON()
      assert.match(id, /^[\da-f-]{36}$/)
      assert.deepEqual(quote, { method: 'qrph', amountCentavos: 25000, feeCentavos: 450, feeScheduleVersion: 'test-schedule' })
      sandboxAttempt = id
      return json(route, { id, status: 'Ready', checkoutUrl: 'https://checkout.paymongo.com/cs_synthetic' })
    }
    if (sandboxAttempt && path.endsWith('/checkout/sandbox/' + sandboxAttempt)) {
      assert.equal(otherRole, 'Owner')
      assert.equal(route.request().method(), 'GET')
      if (sandboxStatusReads++ > 0) {
        return json(route, { id: sandboxAttempt, status: 'Verified', acknowledgment: {
          reference: sandboxAttempt, amountCentavos: 25000, feeCentavos: 450, recordedAt: '2026-11-25T04:00:00Z',
        } })
      }
      return json(route, { id: sandboxAttempt, status: 'Ready', checkoutUrl: 'https://checkout.paymongo.com/cs_synthetic' })
    }
    if (path.endsWith('/resident-profile')) {
      assert.ok(otherRole === 'Owner' || otherRole === 'Resident')
      assert.equal(path, '/associations/' + association + '/resident-profile')
      if (otherRole === 'Owner' && profileLoadFails) {
        profileLoadFails = false
        return json(route, { code: 'temporary_error' }, 503)
      }
      return json(route, { accountName: 'riverside-resident', unitCodes: otherRole === 'Owner' ? ['A-12', 'B-04'] : [],
        maskedMobile: otherRole === 'Owner' ? '••• 4821' : null,
        maskedEmail: otherRole === 'Owner' ? 'r•••@example.test' : null, communityUpdates: otherRole === 'Owner' && communityUpdates,
        mobileVerificationAvailable: otherRole === 'Owner',
        associationMobile: { verified: otherRole === 'Owner' && mobileVerified ? '••• 5726' : null,
          pending: otherRole === 'Owner' && mobilePending ? '••• 5726' : null, statementSmsEnabled } })
    }
    if (path === '/associations/' + association + '/resident-profile/mobile/verify') {
      assert.equal(otherRole, 'Owner')
      assert.deepEqual(route.request().postDataJSON(), { number: '09170005726' })
      mobilePending = true
      return json(route, { submitted: true })
    }
    if (path === '/associations/' + association + '/resident-profile/mobile/confirm') {
      assert.equal(otherRole, 'Owner')
      assert.equal(mobilePending, true)
      if (route.request().postDataJSON().code !== '38170562') return json(route, { code: 'resident_mobile.invalid_code' }, 400)
      mobilePending = false
      mobileVerified = true
      return empty(route)
    }
    if (path === '/associations/' + association + '/resident-profile/mobile') {
      assert.equal(otherRole, 'Owner')
      assert.equal(route.request().method(), 'DELETE')
      mobilePending = false
      mobileVerified = false
      statementSmsEnabled = false
      return empty(route)
    }
    if (path === '/associations/' + association + '/resident-profile/mobile/statement-sms') {
      assert.equal(otherRole, 'Owner')
      assert.equal(mobileVerified, true)
      assert.equal(route.request().method(), 'PUT')
      assert.deepEqual(route.request().postDataJSON(), { enabled: !statementSmsEnabled })
      statementSmsEnabled = !statementSmsEnabled
      return empty(route)
    }
    if (path.endsWith('/resident-profile/consent')) {
      assert.equal(path, '/associations/' + association + '/resident-profile/consent')
      assert.equal(otherRole, 'Owner')
      assert.equal(route.request().method(), 'PUT')
      const draft = route.request().postDataJSON()
      assert.deepEqual(draft, { communityUpdates: !communityUpdates })
      if (consentSaveFails) {
        consentSaveFails = false
        return json(route, { code: 'temporary_error' }, 503)
      }
      communityUpdates = draft.communityUpdates
      return empty(route)
    }
    if (path.endsWith('/privacy-requests')) {
      assert.ok(otherRole === 'Owner' || otherRole === 'Resident')
      if (route.request().method() === 'GET') {
        return json(route, { items: otherRole === 'Owner' ? privacyRequests.map(request => ({ ...request, requesterId: null, emailStatus: null })) : [], nextCursor: null })
      }
      assert.equal(otherRole, 'Owner')
      const request = route.request().postDataJSON()
      assert.equal(request.notifyByEmail, request.kind === 'Export')
      privacyRequests.unshift({ ...request, requesterId: successorUserId,
        requestedAt: request.kind === 'Export' ? new Date().toISOString() : '2026-11-25T00:00:00Z',
        closedAt: null, outcome: null, response: null, exportAvailableUntil: null, emailStatus: null })
      return empty(route)
    }
    if (path.endsWith('/privacy-requests/review')) {
      assert.equal(otherRole, 'AssociationAdmin')
      const openOnly = new URL(route.request().url()).searchParams.get('openOnly') === 'true'
      return json(route, { items: privacyRequests.filter(request => !openOnly || !request.closedAt), nextCursor: null })
    }
    if (path.includes('/privacy-requests/review/') && path.endsWith('/close')) {
      assert.equal(otherRole, 'AssociationAdmin')
      const request = privacyRequests.find(item => item.id === path.split('/').at(-2))
      assert.ok(request)
      const { approveExport, ...closure } = route.request().postDataJSON()
      assert.equal(approveExport, request.kind === 'Export')
      const closedAt = approveExport ? new Date().toISOString() : '2026-11-25T02:00:00Z'
      Object.assign(request, closure, { closedAt, emailStatus: request.notifyByEmail ? 'NotAttempted' : null,
        exportAvailableUntil: approveExport ? new Date(Date.parse(closedAt) + 7 * 86400000).toISOString() : null })
      return empty(route)
    }
    if (path.endsWith('/privacy-requests/email-contact')) {
      assert.equal(otherRole, 'Owner')
      return json(route, privacyContact)
    }
    if (path.endsWith('/privacy-requests/email-contact/verify')) {
      assert.equal(otherRole, 'Owner')
      assert.deepEqual(route.request().postDataJSON(), { email: 'privacy@example.test' })
      privacyContact = { verified: false, pending: true }
      return json(route, { submitted: true })
    }
    if (path.endsWith('/privacy-requests/email-contact/confirm')) {
      assert.equal(otherRole, 'Owner')
      assert.deepEqual(route.request().postDataJSON(), { code: 'A'.repeat(32) })
      privacyContact = { verified: true, pending: false }
      return empty(route)
    }
    if (path.includes('/privacy-requests/review/') && path.endsWith('/email')) {
      assert.equal(otherRole, 'AssociationAdmin')
      const request = privacyRequests.find(item => item.id === path.split('/').at(-2))
      assert.ok(request?.closedAt && request.notifyByEmail && privacyContact.verified)
      request.emailStatus = 'Submitted'
      return json(route, { status: request.emailStatus })
    }
    if (path.includes('/privacy-requests/') && path.endsWith('/export')) {
      assert.equal(otherRole, 'Owner')
      assert.equal(route.request().method(), 'POST')
      const request = privacyRequests.find(item => item.id === path.split('/').at(-2))
      assert.ok(request?.exportAvailableUntil)
      return route.fulfill({ status: 200, contentType: 'application/json',
        headers: { 'Content-Disposition': 'attachment; filename=komunidad-personal-data.json' },
        json: { schemaVersion: 1, requestId: request.id } })
    }
    if (path.includes('/announcements/') && path.endsWith('/withdraw')) {
      assert.equal(otherRole, 'BoardMember')
      const id = path.split('/').at(-2)
      announcements = announcements.filter(item => item.id !== id)
      return empty(route)
    }
    if (path.endsWith('/audit-events')) {
      const query = new URL(route.request().url()).searchParams
      if (query.has('after')) {
        assert.equal(query.get('after'), '1')
        assert.equal(query.get('through'), '2')
        return json(route, { items: [{ sequence: 2, event: { action: 'unit.insert', entity: 'Unit', entityId: 'A-12' } }],
          nextCursor: null, through: 2 })
      }
      return json(route, { items: [{ sequence: 1, event: { action: 'association.insert',
        actorId: outgoingUserId, occurredAtMicros: 1795622400000000 } }], nextCursor: 1, through: 2 })
    }
    if (path.endsWith('/billing/rates')) {
      if (route.request().method() === 'GET') {
        const items = billingRate ? [{ ...billingRate, canDecide: settingsOfficer && billingRate.status === 'pending' }] : []
        return json(route, { today: '2026-11-25', rates: { items, nextCursor: null } })
      }
      const rate = route.request().postDataJSON()
      assert.deepEqual(rate, {
        target: 'Unit', basis: 'Flat', rateClass: null, amountCentavos: 1234, effectiveFrom: '2026-11-25',
      })
      billingRate = { ...rate, id: invitation, status: 'pending', canDecide: false }
      return json(route, billingRate, 201)
    }
    if (path.endsWith('/billing/rates/' + invitation + '/approve')) {
      assert.equal(settingsOfficer, true)
      assert.equal(route.request().headers()['content-type'], 'application/pdf')
      billingRate = { ...billingRate, status: 'approved', resolutionSha256: 'a'.repeat(64) }
      return json(route, billingRate)
    }
    if (path.endsWith('/billing/preview')) {
      assert.equal(new URL(route.request().url()).searchParams.get('asOf'), '2026-11-25')
      return json(route, { asOf: '2026-11-25', units: { nextCursor: null, items: [{
        unitId: invitation, code: 'A-12', totalCentavos: 1234, issue: null, lines: [{
          spaceId: null, code: 'A-12', target: 'Unit', rateClass: null, basis: 'Flat', rateCentavos: 1234,
          quantity: 1, amountCentavos: 1234, issue: null,
        }],
      }] } })
    }
    if (path.endsWith('/finance-reports/exceptions')) {
      assert.equal(auditOfficer, true)
      const query = new URL(route.request().url()).searchParams
      const row = { sequence: 8, recordedAt: '2026-11-25T19:00:00Z', category: 'waivers', kind: 'penalty_waived',
        unitCode: 'A-12', amountCentavos: -250, settingKey: null, effectiveAt: null }
      if (query.get('category') === 'settings') {
        assert.equal(query.get('from'), '2026-11-01')
        return json(route, { items: [{ ...row, sequence: 2, category: 'settings', kind: 'setting_approved', unitCode: null,
          amountCentavos: null, settingKey: 'billing.grace_days', effectiveAt: '2026-12-01T00:00:00Z' }], nextCursor: null, through: 10 })
      }
      if (query.has('before')) {
        assert.equal(query.get('before'), '8')
        assert.equal(query.get('through'), '10')
        return json(route, { items: [{ ...row, sequence: 5, kind: 'dues_reversed', category: 'reversals' }], nextCursor: null, through: 10 })
      }
      return json(route, { items: [row], nextCursor: 8, through: 10 })
    }
    if (path.endsWith('/finance-reports/delinquency')) {
      assert.equal(otherRole, 'BoardMember')
      return json(route, { asOf: '2026-11-25', graceDays: 5, totalOverdueDuesCentavos: 35000,
        units: [{ unitCode: 'A-12', overduePeriods: 2, overdueDuesCentavos: 35000, outstandingCentavos: 35000 }] })
    }
    if (path.endsWith('/finance-reports/good-standing')) {
      assert.equal(otherRole, 'BoardMember')
      return json(route, { asOf: '2026-11-25', totalUnits: 4, unitCodes: ['A-10', 'A-11', 'B-04'] })
    }
    if (path.endsWith('/finance-reports/annual')) {
      assert.ok(otherRole === 'Treasurer' || otherRole === 'BoardMember' || !otherRole && auditOfficer)
      const year = Number(new URL(route.request().url()).searchParams.get('year') ?? 2026)
      return json(route, { year, through: year === 2026 ? '2026-11-25' : year + '-12-31', isClosedYear: year < 2026,
        netCollectionsCentavos: 12500, approvedExpensesCentavos: 5500,
        months: [{ month: year + '-11-01', grossCollectionsCentavos: 13000, collectionAdjustmentsCentavos: -500,
          netCollectionsCentavos: 12500, approvedExpensesCentavos: 5500 }],
        expenses: [{ fund: 'Operating', category: 'Security', amountCentavos: 5500 }] })
    }
    if (path.includes('/finance-reports/annual/2025/reconciliation') && path.includes('/packages')) {
      assert.equal(path.split('/').at(7), annualReconciliation?.id)
      if (path.endsWith('/packages') && route.request().method() === 'GET') {
        return json(route, { isCurrent: true, items: annualStatementPackage ? [annualStatementPackage] : [], nextCursor: null })
      }
      if (path.endsWith('/packages')) {
        assert.equal(otherRole, 'Treasurer')
        const content = route.request().postData()
        assert.match(content, /name="statement"; filename="statement.pdf"/)
        assert.match(content, /name="certification"; filename="certification.pdf"/)
        assert.doesNotMatch(content, /name="auditReport"/)
        const id = content.match(/name="packageId"\r\n\r\n([a-f0-9-]+)/)?.[1]
        assert.ok(id)
        annualStatementPackage = { id, preparedAt: '2026-11-25T04:00:00Z', hasCertification: true, hasAuditReport: false }
        return empty(route)
      }
      assert.equal(path.split('/').at(-2), annualStatementPackage.id)
      return route.fulfill({ contentType: 'application/zip', headers: { 'Content-Disposition': 'attachment; filename=annual-statement-2025.zip' },
        body: Buffer.from('504b0506000000000000000000000000000000000000', 'hex') })
    }
    if (path.includes('/finance-reports/annual/2025/reconciliation')) {
      const reconciliationPath = '/finance-reports/annual/2025/reconciliation'
      if (path.endsWith(reconciliationPath) && route.request().method() === 'GET') {
        return json(route, { year: 2025, ledgerSha256: 'a'.repeat(64), ledger: reconciliationLedger,
          revisions: annualReconciliation ? [annualReconciliation] : [], nextCursor: null })
      }
      if (path.endsWith(reconciliationPath)) {
        assert.equal(otherRole, 'Treasurer')
        const { id, ledgerSha256, funds } = route.request().postDataJSON()
        assert.equal(ledgerSha256, 'a'.repeat(64))
        assert.deepEqual(funds.map(fund => [fund.fund, fund.collectionsCentavos, fund.otherMovementCentavos]),
          [['Operating', 10000, -500], ['Reserve', 2500, 500]])
        annualReconciliation = { id, funds, submittedBy: successorUserId, submittedAt: '2026-11-25T02:00:00Z',
          matchesLedger: true, ledger: reconciliationLedger, outcome: null, decidedAt: null, decisionReference: null }
        return empty(route)
      }
      assert.equal(path.split('/').at(-2), annualReconciliation?.id)
      if (path.endsWith('/decision')) {
        assert.equal(otherRole, 'BoardMember')
        assert.deepEqual(route.request().postDataJSON(), { outcome: 'Signed', reference: 'Board resolution 2026-01' })
        annualReconciliation = { ...annualReconciliation, outcome: 'Signed', decidedAt: '2026-11-25T03:00:00Z',
          decisionReference: 'Board resolution 2026-01' }
        return empty(route)
      }
      assert.ok(path.endsWith('/statement.csv') && annualReconciliation.outcome === 'Signed')
      return route.fulfill({ contentType: 'text/csv', headers: { 'Content-Disposition': 'attachment; filename=annual-reconciliation-2025.csv' },
        body: 'Fund,Verified closing PHP\r\nOperating,540.00\r\nReserve,80.00\r\n' })
    }
    if (path.endsWith('/finance-reports/collections.csv')) {
      assert.equal(route.request().method(), 'POST')
      assert.equal(new URL(route.request().url()).searchParams.get('year'), '2026')
      return route.fulfill({ contentType: 'text/csv', body: 'Month,Through,Gross collections PHP,Adjustments PHP,Net collections PHP\r\n2026-11,2026-11-25,130.00,-5.00,125.00\r\n' })
    }
    if (path.endsWith('/finance-reports/board-pack.pdf')) {
      assert.equal(auditOfficer, true)
      assert.equal(route.request().method(), 'POST')
      assert.equal(new URL(route.request().url()).searchParams.get('month'), '2025-11-01')
      return route.fulfill({ contentType: 'application/pdf', body: '%PDF-1.4\n% synthetic PDF response\n%%EOF\n' })
    }
    if (path.includes('/finance-reports/member-rosters')) {
      assert.equal(otherRole, 'BoardMember')
      if (path.endsWith('/member-rosters')) {
        if (route.request().method() === 'GET') return json(route, { items: capturedRoster ? [capturedRoster] : [], nextCursor: null })
        const { id } = route.request().postDataJSON()
        capturedRoster = { id, asOf: '2026-11-25', rowCount: 2, capturedAt: '2026-11-25T01:00:00Z',
          recordedAt: null, secretary: null, president: null }
        return empty(route)
      }
      assert.equal(path.split('/').at(-2), capturedRoster.id)
      if (path.endsWith('/certify')) {
        const content = route.request().postData()
        assert.match(content, /name="secretary"\r\n\r\nAda Secretary/)
        assert.match(content, /name="president"\r\n\r\nBen President/)
        assert.match(content, /name="roster"; filename="signed-roster.pdf"/)
        Object.assign(capturedRoster, { recordedAt: '2026-11-25T02:00:00Z', secretary: 'Ada Secretary', president: 'Ben President' })
        return empty(route)
      }
      if (path.endsWith('/reference.csv')) {
        return route.fulfill({ contentType: 'text/csv', headers: { 'Content-Disposition': 'attachment; filename=hoa-roster-reference-2026-11-25.csv' },
          body: 'As of,Name\r\n2026-11-25,Synthetic owner\r\n' })
      }
      assert.ok(path.endsWith('/certified.pdf') && capturedRoster.recordedAt)
      return route.fulfill({ contentType: 'application/pdf', headers: { 'Content-Disposition': 'attachment; filename=hoa-certified-roster-2026-11-25.pdf' },
        body: '%PDF-1.4\n% synthetic signed roster\n%%EOF' })
    }
    if (path.endsWith('/finance-reports/members.csv')) {
      assert.equal(otherRole, 'BoardMember')
      assert.equal(route.request().method(), 'POST')
      return route.fulfill({ headers: { 'Content-Type': 'text/csv; charset=utf-8',
        'Content-Disposition': 'attachment; filename="dhsud-member-list-draft-2026-11-25.csv"' },
        body: 'As of,Name,Ownership,Phase,Block,Lot / unit code\r\n' })
    }
    if (path.endsWith('/budgets')) {
      if (route.request().method() === 'GET') {
        return json(route, { year: 2026, asOf: '2026-11-25', approved: approvedBudget ?? null,
          pending: budgetProposal ? { ...budgetProposal, canDecide: otherRole === 'BoardMember' } : null,
          latestDecline: null, funds: ['Operating', 'Reserve'], categories: ['Capital project', 'Security'],
          actuals: expense?.status === 'Approved' ? [{ fund: expense.fund, category: expense.category, amountCentavos: expense.amountCentavos }] : [] })
      }
      assert.equal(otherRole, 'Treasurer')
      const { id, year, lines } = route.request().postDataJSON()
      assert.match(id, /^[0-9a-f-]{36}$/)
      assert.equal(year, 2026)
      assert.deepEqual(lines, [{ fund: 'Reserve', category: 'Capital project', amountCentavos: 3000000 }])
      budgetProposal = { id, lines, decidedAt: null, declineReason: null }
      return empty(route)
    }
    if (budgetProposal && path.endsWith('/budgets/' + budgetProposal.id + '/approve')) {
      assert.equal(otherRole, 'BoardMember')
      assert.equal(route.request().headers()['content-type'], 'application/pdf')
      assert.ok(route.request().postDataBuffer().toString().startsWith('%PDF-'))
      approvedBudget = { ...budgetProposal, decidedAt: '2026-11-25T08:00:00Z', canDecide: false }
      budgetProposal = undefined
      return empty(route)
    }
    if (path.endsWith('/expenses')) {
      if (route.request().method() === 'GET') {
        const boardQueue = new URL(route.request().url()).searchParams.get('boardQueue') === 'true'
        const items = !expense || boardQueue && expense.status !== 'Needs board approval' ? [] :
          [{ ...expense, canDecide: otherRole === 'BoardMember' && expense.status === 'Needs board approval' }]
        return json(route, { today: '2026-11-25', approvalLimitCentavos: 2000000, expenses: { items, nextCursor: null } })
      }
      assert.equal(otherRole, 'Treasurer')
      const { id, evidence, ...details } = route.request().postDataJSON()
      assert.match(id, /^[0-9a-f-]{36}$/)
      assert.equal(evidence, depositProof.toString('base64'))
      assert.deepEqual(details, { expenseOn: '2026-11-25', category: 'Capital project', fund: 'Reserve',
        payee: 'Synthetic Roofing', amountCentavos: 2450050 })
      expense = { ...details, id, status: 'Needs board approval' }
      return empty(route)
    }
    if (expense && path.endsWith('/expenses/' + expense.id + '/decision')) {
      assert.equal(otherRole, 'BoardMember')
      assert.deepEqual(route.request().postDataJSON(), { approved: true, reason: null })
      expense = { ...expense, status: 'Approved' }
      return empty(route)
    }
    if (path.endsWith('/billing/penalties/review')) {
      assert.equal(otherRole, 'Treasurer')
      return json(route, { assessedOn: '2026-11-25', monthlyPercent: 5, graceDays: 4,
        reviewHash: penaltyRun ? null : 'b'.repeat(64), totalCentavos: 50, postedRun: penaltyRun ?? null,
        lines: penaltyRun ? [] : [{ unitCode: 'A-12', chargeId: invitation, dueOn: '2026-10-15', spaceCode: null,
          principalCentavos: 1000, amountCentavos: 50 }] })
    }
    if (path.endsWith('/billing/penalties')) {
      assert.equal(otherRole, 'Treasurer')
      assert.deepEqual(route.request().postDataJSON(), { assessedOn: '2026-11-25', reviewHash: 'b'.repeat(64) })
      penaltyRun = { id: invitation, assessedOn: '2026-11-25', monthlyPercent: 5, entryCount: 1, totalCentavos: 50 }
      return json(route, penaltyRun)
    }
    if (path.endsWith('/billing/runs/review')) {
      assert.equal(new URL(route.request().url()).searchParams.get('dueOn'), '2026-11-25')
      return json(route, { period: '2026-11-01', dueOn: '2026-11-25', reviewHash: billingRun ? null : '1'.repeat(64),
        postedRun: billingRun ?? null, entryCount: 1, blockedUnitCount: 0, totalCentavos: 1234, units: billingRun ? [] : [{
          unitId: invitation, code: 'A-12', totalCentavos: 1234, issue: null, lines: [{
            spaceId: null, code: 'A-12', target: 'Unit', rateClass: null, basis: 'Flat', rateCentavos: 1234,
            quantity: 1, amountCentavos: 1234, issue: null,
          }],
        }] })
    }
    if (path.endsWith('/billing/runs')) {
      assert.equal(otherRole, 'Treasurer')
      assert.deepEqual(route.request().postDataJSON(), { dueOn: '2026-11-25', reviewHash: '1'.repeat(64) })
      billingRun = { id: invitation, dueOn: '2026-11-25', unitCount: 1, entryCount: 1, totalCentavos: 1234 }
      return json(route, billingRun)
    }
    if (path.endsWith('/billing/runs/' + invitation + '/deliver-statements')) {
      assert.equal(otherRole, 'Treasurer')
      const receipt = { delivered: statementSent ? 0 : 1, alreadyDelivered: statementSent ? 1 : 0, noRecipient: 0 }
      statementSent = true
      return json(route, receipt)
    }
    if (path.endsWith('/billing/runs/' + invitation + '/email-statements')) {
      assert.equal(otherRole, 'Treasurer')
      assert.equal(statementSent, true)
      return json(route, { submitted: 1, unconfirmed: 0, previouslyAttempted: 0, awaitingVerifiedEmail: 0, remaining: 0 })
    }
    if (path.endsWith('/billing/runs/' + invitation + '/sms-statements')) {
      assert.equal(otherRole, 'Treasurer')
      assert.equal(statementSent, true)
      statementSmsBatch++
      return json(route, { submitted: statementSmsBatch === 1 ? 4 : 0, unconfirmed: statementSmsBatch === 1 ? 0 : 1,
        skipped: 0, previouslyAttempted: statementSmsBatch === 1 ? 0 : 4, remaining: statementSmsBatch === 1 ? 1 : 0 })
    }
    if (path.endsWith('/units/imports')) {
      const hash = new URL(route.request().url()).searchParams.get('reviewHash')
      assert.equal(route.request().headers()['content-type'], 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet')
      if (route.request().postDataBuffer().toString('ascii') === 'invalid') {
        assert.equal(hash, null)
        return json(route, { importId: null, reviewHash: 'b'.repeat(64), unitCount: 0, occupancyCount: 0,
          issues: [{ sheet: 'Occupants', row: 2, code: 'import.unknown_unit' }] })
      }
      if (hash) {
        assert.equal(hash, 'a'.repeat(64))
        importedUnit = { id: successorUserId, code: 'IMPORT-1' }
      }
      return json(route, { importId: hash ? association : null, reviewHash: 'a'.repeat(64), unitCount: 1, occupancyCount: 1, issues: [] })
    }
    if (path.endsWith('/imports')) {
      assert.equal(new URL(route.request().url()).searchParams.get('asOf'), '2026-11-25')
      assert.equal(route.request().headers()['content-type'], 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet')
      openingBalance = { id: invitation, unitCode: 'A-12', sourceRow: 2, amountCentavos: 1234,
        asOf: '2026-11-25', status: 'pending', flagReason: null }
      return json(route, { importId: association, rowCount: 1, totalCentavos: 1234, issues: [] })
    }
    if (path.endsWith('/opening-balances')) {
      const pendingOnly = new URL(route.request().url()).searchParams.get('pendingOnly') === 'true'
      const items = openingBalance && (!pendingOnly || openingBalance.status === 'pending') ? [openingBalance] : []
      return json(route, { items, nextCursor: null })
    }
    if (path.endsWith('/opening-balances/' + invitation + '/sign-off')) {
      assert.equal(otherRole, 'Treasurer')
      assert.deepEqual(route.request().postDataJSON(), { approved: true, reason: null })
      openingBalance.status = 'posted'
      return json(route, openingBalance)
    }
    if (path.endsWith('/invitations/email')) {
      const body = route.request().postDataJSON()
      assert.equal(body.email, 'member@example.test')
      assert.equal(body.invitation.username, 'test-member')
      issued = true
      return json(route, { id: invitation, tenantId: association, token, delivery: 'unconfirmed', expiresAt: '2026-12-01T00:00:00Z' }, 201)
    }
    if (path.endsWith('/memberships')) {
      return json(route, { items: [
        { userId: outgoingUserId, role: 'AssociationAdmin', startsAt: '2020-01-01T00:00:00Z', endsAt: effectiveAt, isRevoked: false },
        { userId: successorUserId, role: 'Owner', startsAt: '2020-01-01T00:00:00Z', endsAt: null, isRevoked: membershipRevoked },
        { userId: successorUserId, role: 'Resident', startsAt: '2020-01-01T00:00:00Z', endsAt: null, isRevoked: false },
      ], nextCursor: null })
    }
    if (path.endsWith(`/memberships/${successorUserId}/Owner/revoke`)) {
      assert.deepEqual(route.request().postDataJSON(), { reason: 'access_revoked' })
      membershipRevoked = true
      return empty(route)
    }
    if (path.endsWith('/officer-turnovers/preview')) {
      const body = route.request().postDataJSON()
      assert.equal(body.outgoingUserId, outgoingUserId)
      assert.equal(body.successorUserId, successorUserId)
      return json(route, { ...body, effectiveAt })
    }
    if (path.endsWith('/officer-turnovers')) {
      if (route.request().method() === 'GET') {
        return json(route, { items: handover ? [handover] : [], nextCursor: null })
      }
      const plan = route.request().postDataJSON()
      assert.equal(plan.expectedEffectiveAt, effectiveAt)
      handover = { id: invitation, plan: { ...plan, effectiveAt }, status: 'scheduled' }
      return json(route, handover, 201)
    }
    if (path.endsWith('/units')) {
      if (currentProject && route.request().method() === 'GET') {
        return json(route, { items: [{ id: invitation, code: 'R-101' }], nextCursor: null })
      }
      if (route.request().method() === 'GET') return json(route, { items: [unit, importedUnit].filter(Boolean), nextCursor: null })
      assert.equal(route.request().postDataJSON().code, 'A-12')
      unit = { id: invitation, code: 'A-12' }
      return json(route, unit, 201)
    }
    if (path.endsWith('/units/statements')) {
      return json(route, { items: [unit], nextCursor: null })
    }
    if (path.endsWith('/units/payment-plans')) {
      assert.equal(otherRole, 'Treasurer')
      return json(route, { items: paymentPlan ? [paymentPlan] : [], nextCursor: null })
    }
    const planPath = '/units/' + invitation + '/payment-plan'
    if (path.endsWith(planPath + '/terms')) {
      assert.equal(otherRole, 'Treasurer')
      return json(route, { unitCode: unit.code, totalCentavos: 9901, firstDueOn: '2026-12-01', ownerGrantId: successorUserId })
    }
    if (path.endsWith(planPath)) {
      if (route.request().method() === 'GET') {
        assert.equal(otherRole, 'Owner')
        return paymentPlan ? json(route, paymentPlan) : empty(route)
      }
      assert.equal(otherRole, 'Treasurer')
      const { id, ...terms } = route.request().postDataJSON()
      assert.match(id, /^[0-9a-f-]{36}$/)
      assert.deepEqual(terms, { months: 3, expectedTotalCentavos: 9901, expectedFirstDueOn: '2026-12-01', expectedOwnerGrantId: successorUserId })
      paymentPlan = { id, unitId: invitation, unitCode: unit.code, totalCentavos: 9901, months: 3,
        firstDueOn: '2026-12-01', status: 'Awaiting owner acceptance', acceptedAt: null }
      return json(route, paymentPlan)
    }
    if (paymentPlan && path.endsWith(planPath + '/' + paymentPlan.id + '/accept')) {
      assert.equal(otherRole, 'Owner')
      paymentPlan = { ...paymentPlan, status: 'Current', acceptedAt: '2026-11-25T18:00:00Z',
        progress: { paidCentavos: 3500, adjustedCentavos: 0, remainingCentavos: 6401, overdueCentavos: 0, coveredInstallments: 1,
          installments: [{ dueOn: '2026-12-01', amountCentavos: 3301, coveredCentavos: 3301 },
            { dueOn: '2027-01-01', amountCentavos: 3300, coveredCentavos: 199 },
            { dueOn: '2027-02-01', amountCentavos: 3300, coveredCentavos: 0 }] } }
      return empty(route)
    }
    if (path.endsWith('/units/statement-deliveries')) {
      return json(route, otherRole === 'Owner' && statementSent
        ? [{ runId: invitation, unitId: invitation, unitCode: 'A-12', dueOn: '2026-11-25' }] : [])
    }
    if (path.endsWith('/units/billing-contact/verify')) {
      assert.deepEqual(route.request().postDataJSON(), { email: 'payer@example.test' })
      billingEmail = { verified: false, pending: true }
      return json(route, { submitted: true })
    }
    if (path.endsWith('/units/billing-contact/confirm')) {
      assert.deepEqual(route.request().postDataJSON(), { code: 'A'.repeat(32) })
      billingEmail = { verified: true, pending: false }
      return empty(route)
    }
    if (path.endsWith('/units/billing-contact')) return json(route, billingEmail)
    if (path.endsWith('/units/bank-deposits/' + invitation + '/decision-email')) {
      assert.equal(otherRole, 'Treasurer')
      return json(route, { status: 'Submitted' })
    }
    if (path.endsWith('/units/' + invitation + '/statement/charges/' + penaltyId + '/reverse')) {
      assert.equal(otherRole, 'Treasurer')
      assert.deepEqual(route.request().postDataJSON(), { reason: 'Duplicate assessment' })
      penaltyCredit = { id: penaltyId, chargeId: penaltyId, amountCentavos: -50, effectiveOn: '2026-11-25', reason: 'Duplicate assessment' }
      return json(route, penaltyCredit)
    }
    if (path.endsWith('/units/' + invitation + '/statement/charges/' + invitation + '/reverse')) {
      assert.equal(otherRole, 'Treasurer')
      assert.deepEqual(route.request().postDataJSON(), { reason: 'Duplicate charge' })
      duesReversal = { id: association, chargeId: invitation, amountCentavos: -1000,
        effectiveOn: '2026-11-25', reason: 'Duplicate charge' }
      return json(route, duesReversal)
    }
    if (path.endsWith('/units/' + invitation + '/payments')) {
      assert.equal(otherRole, 'Treasurer')
      const { requestId, ...details } = route.request().postDataJSON()
      assert.match(requestId, /^[0-9a-f-]{36}$/)
      assert.deepEqual(details, { amountCentavos: 125, method: 'Check', invoiceNumber: '000124' })
      officePayment = { id: requestId, ...details, receivedOn: '2026-11-25' }
      return json(route, officePayment)
    }
    if (officePayment && path.endsWith('/units/' + invitation + '/payments/' + officePayment.id + '/reverse')) {
      assert.equal(otherRole, 'Treasurer')
      assert.deepEqual(route.request().postDataJSON(), { reason: 'Check returned' })
      paymentReversal = { id: outgoingUserId, paymentId: officePayment.id, amountCentavos: 125, effectiveOn: '2026-11-25' }
      return json(route, paymentReversal)
    }
    if (path.endsWith('/units/bank-deposits/' + invitation + '/proof')) {
      return route.fulfill({ status: 200, contentType: 'image/png', body: depositProof })
    }
    if (path.endsWith('/units/bank-deposits/' + invitation + '/decision')) {
      assert.equal(otherRole, 'Treasurer')
      assert.deepEqual(route.request().postDataJSON(), { approved: true, reason: null })
      reviewedDeposit = { ...reviewedDeposit, status: 'Verified', canReconcile: true, canCorrect: true }
      return json(route, reviewedDeposit)
    }
    if (path.endsWith('/units/bank-deposits/' + invitation + '/reconcile')) {
      assert.equal(otherRole, 'Treasurer')
      assert.deepEqual(route.request().postDataJSON(), { statementOn: '2026-11-25', statementReference: 'LINE-01', amountCentavos: 725 })
      reviewedDeposit = { ...reviewedDeposit, status: 'Reconciled', canReconcile: false,
        statementMatch: { statementOn: '2026-11-25', statementReference: 'LINE-01' } }
      return json(route, reviewedDeposit)
    }
    if (path.endsWith('/units/bank-deposits/' + invitation + '/correct')) {
      assert.equal(otherRole, 'Treasurer')
      assert.deepEqual(route.request().postDataJSON(), { reason: 'Credited to the wrong unit' })
      reviewedDeposit = { ...reviewedDeposit, status: 'Corrected', canCorrect: false }
      return json(route, reviewedDeposit)
    }
    if (path.endsWith('/units/bank-deposits')) {
      const onlyPending = new URL(route.request().url()).searchParams.get('pendingOnly') === 'true'
      return json(route, { items: onlyPending && reviewedDeposit.status !== 'Pending' ? [] : [reviewedDeposit], nextCursor: null })
    }
    if (path.endsWith('/units/' + invitation + '/bank-deposits')) {
      assert.ok(otherRole === 'Owner' || otherRole === 'Resident')
      if (route.request().method() === 'GET') return json(route, { items: ownerDeposit ? [ownerDeposit] : [], nextCursor: null })
      const { requestId, ...data } = route.request().postDataJSON()
      assert.deepEqual(data, { amountCentavos: 225, bank: 'BPI', reference: 'BANK-02', proof: depositProof.toString('base64') })
      ownerDeposit = { ...reviewedDeposit, ...data, id: requestId, status: 'Pending' }
      return json(route, ownerDeposit)
    }
    if (path.endsWith('/statement/charges/' + successorUserId + '/dispute')) {
      assert.equal(otherRole, 'Owner')
      const { reason } = route.request().postDataJSON()
      assert.equal(reason, 'Please check the parking rate.')
      dispute = { chargeId: successorUserId, unitCode: 'A-12', spaceCode: 'P-01', dueOn: '2026-11-25',
        amountCentavos: 234, reason, status: 'Open', canDecide: true, decisionReason: null }
      return empty(route)
    }
    if (path.endsWith('/units/charge-disputes')) {
      assert.ok(otherRole === 'BoardMember' || otherRole === 'Treasurer' || settingsOfficer)
      const openOnly = new URL(route.request().url()).searchParams.get('openOnly') === 'true'
      return json(route, { items: dispute && (!openOnly || dispute.status === 'Open') ? [dispute] : [], nextCursor: null })
    }
    if (path.endsWith('/units/charge-disputes/' + successorUserId + '/decision')) {
      assert.equal(otherRole, 'BoardMember')
      const { waived, reason } = route.request().postDataJSON()
      assert.equal(waived, false)
      assert.equal(reason, 'The published rate applies.')
      dispute = { ...dispute, status: 'Upheld', canDecide: false, decisionReason: reason }
      return empty(route)
    }
    if (path.endsWith('/units/' + invitation + '/penalty-preview')) {
      assert.equal(otherRole, 'Owner')
      assert.equal(dispute?.status, 'Open')
      return json(route, { asOf: '2026-12-01', monthlyPercent: 5, graceDays: 4, totalEstimatedCentavos: 0,
        charges: [{ chargeId: successorUserId, dueOn: '2026-11-25', spaceCode: 'P-01', outstandingCentavos: 234,
          planProtectedCentavos: 0, disputePaused: true, estimatedCentavos: 0 }] })
    }
    if (path.endsWith('/units/' + invitation + '/statement/year-end.csv')) {
      assert.ok(otherRole === 'Owner' || otherRole === 'Resident')
      assert.equal(route.request().method(), 'GET')
      const year = new URL(route.request().url()).searchParams.get('year')
      const lease = otherRole === 'Resident'
      assert.equal(year, lease ? '2026' : '2025')
      if (!lease && yearEndTemporaryError) {
        yearEndTemporaryError = false
        return json(route, { code: 'temporary_error' }, 503)
      }
      return route.fulfill({ contentType: 'text/csv',
        headers: { 'Content-Disposition': 'attachment; filename=year-end-statement-' + year + '.csv' },
        body: 'Field,Value\r\nUnit,"A-12"\r\nPeriod start (PH),' + (lease ? '2026-11-25' : '2025-01-01') + '\r\nClosing balance (PHP),9.84\r\n' })
    }
    if (path.endsWith('/units/' + invitation + '/statement')) {
      const query = new URL(route.request().url()).searchParams
      const through = '2026-11-25T18:00:00+00:00'
      const after = Number(query.get('after') ?? 0)
      if (query.has('after')) {
        assert.ok(after >= 1 && after <= 4)
        assert.equal(query.get('asOf'), '2026-11-25')
        assert.equal(query.get('through'), through)
      }
      const dates = { period: '2026-11-01', dueOn: '2026-11-25', entryOn: '2026-11-25' }
      const entries = [
        { ...dates, id: invitation, spaceCode: null, amountCentavos: 1000, balanceCentavos: 750,
          originalChargeId: null, canReverse: otherRole === 'Treasurer' && !duesReversal },
        { ...dates, id: successorUserId, spaceCode: 'P-01', amountCentavos: 234, balanceCentavos: 984,
          originalChargeId: null, canReverse: false, canDispute: otherRole === 'Owner' && !dispute,
          disputeStatus: otherRole === 'Owner' ? dispute?.status : null,
          disputeDecisionReason: otherRole === 'Owner' ? dispute?.decisionReason : null },
      ]
      if (duesReversal) entries.push({ ...dates, id: duesReversal.id, spaceCode: null, amountCentavos: -1000,
        balanceCentavos: -16, originalChargeId: invitation, canReverse: false })
      const paymentCentavos = officePayment ? -officePayment.amountCentavos : 0
      const afterPayment = (duesReversal ? -16 : 984) + paymentCentavos
      const paymentReversalCentavos = paymentReversal?.amountCentavos ?? 0
      const balanceCentavos = afterPayment + paymentReversalCentavos
      if (officePayment) entries.push({ id: officePayment.id, entryOn: officePayment.receivedOn, paymentMethod: officePayment.method,
        invoiceNumber: otherRole === 'Treasurer' ? officePayment.invoiceNumber : null,
        amountCentavos: paymentCentavos, balanceCentavos: afterPayment,
        canReverse: otherRole === 'Treasurer' && !paymentReversal, paymentReversed: Boolean(paymentReversal) })
      if (paymentReversal) entries.push({ id: paymentReversal.id, entryOn: paymentReversal.effectiveOn, paymentMethod: officePayment.method,
        originalPaymentId: officePayment.id, amountCentavos: paymentReversalCentavos, balanceCentavos, canReverse: false })
      if (penaltyRun) entries.push({ ...dates, id: penaltyId, amountCentavos: 50, balanceCentavos: balanceCentavos + 50,
        isPenalty: true, canReverse: otherRole === 'Treasurer' && !penaltyCredit })
      return json(route, { unitId: invitation, unitCode: 'A-12', asOf: '2026-11-25', through,
        opening: { asOf: '2026-11-24', amountCentavos: -250 }, duesCentavos: 1234,
        reversalCentavos: duesReversal ? -1000 : 0, paymentCentavos, paymentReversalCentavos, balanceCentavos,
        canPostOfficePayments: otherRole === 'Treasurer' || otherRole === 'PropertyManager',
        canSubmitBankDeposit: otherRole === 'Owner' || otherRole === 'Resident',
        canReadPaymentPlan: otherRole === 'Owner', penaltyCentavos: penaltyRun?.totalCentavos ?? 0,
        penaltyCreditCentavos: penaltyCredit?.amountCentavos ?? 0,
        leaseStartsOn: otherRole === 'Resident' ? '2026-11-25' : null,
        leaseEndsOn: otherRole === 'Resident' ? '2027-01-01' : null,
        charges: { nextCursor: after + 1 < entries.length ? after + 1 : null, items: entries.slice(after, after + 1) } })
    }
    if (path.endsWith('/units/property-nodes')) {
      if (route.request().method() === 'GET') return json(route, { items: location ? [location] : [], nextCursor: null })
      assert.deepEqual(route.request().postDataJSON(), { code: 'B-4', kind: 'Block', parentId: null })
      location = { id: association, code: 'B-4', kind: 'Block', parentId: null }
      return json(route, location, 201)
    }
    if (path.endsWith('/property')) {
      if (route.request().method() === 'GET') return json(route, property)
      assert.deepEqual(route.request().postDataJSON(), { propertyNodeId: association, areaSqm: 65.25 })
      property = { ...property, propertyNodeId: association, areaSqm: 65.25 }
      return empty(route)
    }
    if (path.endsWith('/occupancies')) {
      const data = route.request().postDataJSON()
      const owner = data.relation === 'Owner'
      assert.equal(data.name, owner ? 'Example Owner' : 'Example Tenant')
      const occupancy = { ...data, id: owner ? invitation : successorUserId, isActive: true }
      property.occupancies.items.push(occupancy)
      if (owner) property.billTo = occupancy
      return json(route, occupancy, 201)
    }
    if (path.endsWith('/bill-to')) {
      assert.deepEqual(route.request().postDataJSON(), { occupancyId: successorUserId })
      property.designatedTenantId = successorUserId
      property.billTo = property.occupancies.items.find(item => item.id === successorUserId)
      return empty(route)
    }
    if (path.endsWith('/occupancies/' + successorUserId + '/resident-access')) {
      assert.deepEqual(route.request().postDataJSON(), { grantId: residentGrant.id })
      property.billTo.residentGrantId = residentGrant.id
      return empty(route)
    }
    if (path.endsWith('/billing-inputs')) {
      if (route.request().method() === 'GET') {
        return json(route, { ...rateInputs, areaSqm: property.areaSqm, spaces: { items: space ? [space] : [], nextCursor: null } })
      }
      rateInputs = route.request().postDataJSON()
      assert.deepEqual(rateInputs, { duesClass: 'RESIDENTIAL', shareWeight: 1.25 })
      return empty(route)
    }
    if (path.endsWith('/spaces')) {
      const request = route.request().postDataJSON()
      assert.deepEqual(request, { code: 'P-01', kind: 'Parking', areaSqm: 12.5, rateClass: 'COVERED' })
      space = { ...request, id: successorUserId, active: true }
      return json(route, space, 201)
    }
    if (path.endsWith('/spaces/' + successorUserId)) {
      const request = route.request().postDataJSON()
      assert.deepEqual(request, { kind: 'Parking', areaSqm: 12.5, rateClass: 'COVERED', active: false })
      space = { ...space, ...request }
      return json(route, space)
    }
    if (path.endsWith('/grants')) {
      if (route.request().method() === 'GET') return json(route, { items: [unitGrant, residentGrant].filter(Boolean), nextCursor: null })
      if (route.request().postDataJSON().role === 'Resident') {
        residentGrant = { ...route.request().postDataJSON(), id: successorUserId, revokedAt: null }
        return json(route, residentGrant, 201)
      }
      assert.deepEqual(route.request().postDataJSON(), { userId: successorUserId, role: 'Owner', endsAt: null })
      unitGrant = { id: association, userId: successorUserId, role: 'Owner', endsAt: null, revokedAt: null }
      return json(route, unitGrant, 201)
    }
    if (path.endsWith('/grants/' + association + '/revoke')) {
      unitGrant.revokedAt = new Date().toISOString()
      return empty(route)
    }
    if (path.endsWith('/settings')) {
      return json(route, { name: 'Synthetic association', canManage: !settingsOfficer, canApprove: true,
        userId: settingsOfficer ? successorUserId : outgoingUserId,
        settings: [{ key: 'payments.convenience_fee_enabled', label: 'Enable convenience fees', kind: 'boolean',
          layer: 3, value: settingProposal?.status === 'approved', warning: 'This can increase the cost to residents.' },
        { key: permissionKey, label: 'Board member · Read audit history', kind: 'boolean', layer: 3, value: false },
        { key: 'gate.retention_days', label: 'Visitor and gate log retention', kind: 'integer',
          layer: 3, value: 0, minimum: 0, maximum: 3650 }] })
    }
    if (path.endsWith('/settings/gate-retention-preview')) {
      assert.equal(new URL(route.request().url()).searchParams.get('days'), '365')
      return json(route, { cutoff: '2025-11-27T16:00:00Z', passes: 4, entries: 3, exits: 3, openVisits: 2 })
    }
    if (path.endsWith('/settings/history')) {
      if (currentProject) return json(route, { items: [], nextCursor: null })
      const pendingOnly = new URL(route.request().url()).searchParams.get('pendingOnly')
      return json(route, { items: [permissionProposal, settingProposal]
        .filter(revision => revision && (!pendingOnly || revision.status === 'pending')), nextCursor: null })
    }
    if (path.endsWith('/settings/payments.convenience_fee_enabled')) {
      assert.equal(route.request().method(), 'PUT')
      const body = route.request().postDataJSON()
      assert.deepEqual(body, { value: true, reason: 'board_decision', effectiveAt: null })
      settingProposal = { ...body, id: invitation, key: 'payments.convenience_fee_enabled', status: 'pending',
        proposedBy: outgoingUserId }
      return json(route, settingProposal, 201)
    }
    if (path.endsWith('/settings/versions/' + invitation + '/approval-with-resolution')) {
      assert.equal(settingsOfficer, true)
      assert.equal(route.request().headers()['content-type'], 'application/pdf')
      assert.equal(route.request().postDataBuffer().toString(), '%PDF-1.4\n% Synthetic board resolution\n')
      settingProposal.status = 'approved'
      settingProposal.resolutionSha256 = 'a'.repeat(64)
      return json(route, settingProposal)
    }
    if (path.endsWith('/settings/versions/' + successorUserId + '/decision')) {
      assert.equal(settingsOfficer, true)
      assert.deepEqual(route.request().postDataJSON(), { approved: false })
      permissionProposal.status = 'rejected'
      return json(route, permissionProposal)
    }
    if (path.endsWith('/settings/' + permissionKey)) {
      assert.equal(route.request().method(), 'PUT')
      const body = route.request().postDataJSON()
      assert.deepEqual(body, { value: true, reason: 'board_decision', effectiveAt: null })
      permissionProposal = { ...body, id: successorUserId, key: permissionKey, status: 'pending', proposedBy: outgoingUserId }
      return json(route, permissionProposal, 201)
    }
    if (path.endsWith('/settings/templates/preview')) {
      assert.deepEqual(route.request().postDataJSON(), { template: 'condominium' })
      return json(route, { sourceName: 'Condominium defaults', reviewToken: 'synthetic-review',
        changes: [{ key: 'association.unit_label', label: 'Unit label', layer: 2, current: 'Lot', value: 'Unit' }] })
    }
    if (path.endsWith('/settings/templates/copy')) {
      assert.deepEqual(route.request().postDataJSON(), { template: 'condominium', reviewToken: 'synthetic-review',
        keys: ['association.unit_label'], reason: 'board_decision', effectiveAt: null })
      return json(route, [{ status: 'approved' }], 201)
    }
    if (path.endsWith('/invitations')) {
      assert.equal(path, `/associations/${association}/invitations`)
      if (!acknowledged) return json(route, { code: 'privacy.acknowledgment_required' }, 403)
      return json(route, {
        items: issued ? [{ id: invitation, username: 'test-member', role: 'Owner', status: 'pending', expiresAt: '2026-12-01T00:00:00Z' }] : [],
        nextCursor: null,
      })
    }
    if (path === '/invitations/accept') {
      const body = route.request().postDataJSON()
      assert.equal(body.token, token)
      assert.equal(body.invitationId, invitation)
      assert.equal(body.privacyNoticeVersion, notice.version)
      enrolled = true
      return json(route, { requiresMfa: true })
    }
    throw new Error('Unexpected request ' + path)
  })

  const response = await page.goto(origin + '/onboarding/?association=' + association)
  assert.match(response.headers()['content-security-policy'], /frame-ancestors 'none'/)
  assert.match(response.headers()['content-security-policy'], /img-src 'self'/)
  const logo = page.getByRole('img', { name: 'All I Need I.T. Solutions', exact: true })
  await logo.waitFor()
  await page.waitForFunction(() => document.querySelector('.brand-endorsement img')?.naturalWidth > 0)
  const iconUrl = await page.locator('link[rel="icon"]').getAttribute('href')
  assert.equal(new URL(iconUrl, page.url()).pathname, '/onboarding/favicon.ico')
  assert.ok((await page.request.get(new URL(iconUrl, page.url()).href)).ok())
  await page.getByLabel('Username', { exact: true }).fill('administrator')
  await page.getByLabel('Password', { exact: true }).fill('Synthetic-Password-29!')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await page.getByRole('checkbox', { name: 'I acknowledge the privacy notice.' }).check()
  await page.getByRole('button', { name: 'Acknowledge and continue' }).click()
  await page.getByRole('heading', { name: 'Association dashboard' }).waitFor()
  await page.evaluate(() => document.fonts.ready)
  assert.ok(await page.evaluate(() => [...document.fonts].some(font => font.family.includes('Space Grotesk') && font.status === 'loaded')))
  await page.getByRole('button', { name: 'Skip to workspace content' }).focus()
  await page.keyboard.press('Enter')
  assert.equal(await page.evaluate(() => document.activeElement?.id), 'workspace-main')
  const navigation = page.getByRole('navigation', { name: 'Association workspace' })
  assert.equal(await navigation.getByRole('button', { name: 'Collections Planned', exact: true }).isDisabled(), true)
  assert.equal(await navigation.getByRole('button', { name: 'Units and members', exact: true }).isEnabled(), true)
  assert.equal(await navigation.getByRole('button', { name: 'All associations', exact: true }).count(), 0)
  await page.getByRole('heading', { name: 'Collections, last 12 months' }).waitFor()
  await page.getByText('75%', { exact: true }).waitFor()
  await page.getByText('View monthly totals', { exact: true }).click()
  await page.getByRole('row', { name: /October 2026.*2\.50/ }).waitFor()
  await page.getByText('View monthly totals', { exact: true }).click()
  await page.getByText('No setting changes awaiting approval.', { exact: true }).waitFor()
  await page.getByText('No upcoming officer handovers.', { exact: true }).waitFor()
  await page.getByText('Security contract renewal', { exact: true }).waitFor()
  await page.getByRole('button', { name: 'View compliance calendar', exact: true }).waitFor()
  assert.equal(await page.locator('.dashboard-metrics').evaluate(node => getComputedStyle(node).gridTemplateColumns.split(' ').length), 2)
  assert.equal(await page.locator('.dashboard-panels').evaluate(node => getComputedStyle(node).gridTemplateColumns.split(' ').length), 1)
  await page.setViewportSize({ width: 1260, height: 760 })
  assert.equal(await page.locator('.dashboard-metrics').evaluate(node => getComputedStyle(node).gridTemplateColumns.split(' ').length), 4)
  assert.equal(await page.locator('.dashboard-panels').evaluate(node => getComputedStyle(node).gridTemplateColumns.split(' ').length), 2)
  if (screenshotDirectory) {
    await page.setViewportSize({ width: 1330, height: 900 })
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('association-dashboard')
  }
  await page.setViewportSize({ width: 390, height: 844 })
  await page.getByRole('button', { name: 'Dark mode' }).click()
  assert.equal(await page.locator('.office').getAttribute('data-theme'), 'dark')
  assert.equal(await logo.isVisible(), true)
  await page.getByRole('button', { name: 'Dark mode' }).click()
  await navigation.getByRole('button', { name: 'Invitations', exact: true }).click()
  await page.getByLabel('Account username').fill('test-member')
  await page.getByLabel('Recipient email').fill('member@example.test')
  await page.getByRole('button', { name: 'Send invitation' }).click()
  const fallback = page.getByLabel('Private invitation link')
  await fallback.waitFor()
  const link = await fallback.inputValue()
  assert.match(link, /#tenant=/)

  await page.getByRole('button', { name: 'Officer turnover' }).click()
  await page.getByLabel('Outgoing officer').selectOption(outgoingUserId + ':AssociationAdmin')
  await page.getByLabel('Successor', { exact: true }).selectOption(successorUserId)
  await page.getByLabel('Successor’s term ends (local time)').fill('2030-01-01T12:00')
  await page.getByRole('button', { name: 'Review handover' }).click()
  await page.getByRole('button', { name: 'Schedule handover' }).click()
  await page.getByText('Handover scheduled.', { exact: true }).waitFor()
  assert.ok(handover)

  await navigation.getByRole('button', { name: 'Dashboard', exact: true }).click()
  await page.getByText('Association Admin handover', { exact: true }).waitFor()
  await navigation.getByRole('button', { name: 'Units and members', exact: true }).click()
  await page.getByLabel('Unit code').fill('A-12')
  await page.getByRole('button', { name: 'Create unit' }).click()
  const unitDrawer = page.getByRole('dialog', { name: 'Access for A-12' })
  await unitDrawer.waitFor()
  await unitDrawer.getByText('Add a property location', { exact: true }).click()
  await unitDrawer.getByLabel('Location code').fill('B-4')
  await unitDrawer.getByRole('button', { name: 'Add location', exact: true }).click()
  await unitDrawer.getByText('Property location added.', { exact: true }).waitFor()
  await unitDrawer.getByLabel('Block', { exact: true }).selectOption(association)
  await unitDrawer.getByLabel('Area (m²)').fill('65.25')
  await unitDrawer.getByRole('button', { name: 'Save property details', exact: true }).click()
  await unitDrawer.getByText('Property details saved.', { exact: true }).waitFor()
  await unitDrawer.getByText('Owners and occupants', { exact: true }).click()
  await unitDrawer.getByLabel('Name', { exact: true }).fill('Example Owner')
  await unitDrawer.getByRole('button', { name: 'Add occupancy', exact: true }).click()
  await unitDrawer.getByText('Example Owner', { exact: true }).waitFor()
  await unitDrawer.getByLabel('Name', { exact: true }).fill('Example Tenant')
  await unitDrawer.getByLabel('Relationship', { exact: true }).selectOption('Tenant')
  await unitDrawer.getByLabel('End date (exclusive)', { exact: true }).filter({ visible: true }).fill('2027-01-01')
  await unitDrawer.getByRole('button', { name: 'Add occupancy', exact: true }).click()
  await unitDrawer.getByText('Example Tenant', { exact: true }).waitFor()
  await unitDrawer.getByText('Bill-to recipient', { exact: true }).click()
  await unitDrawer.getByText('Current recipient: Example Owner (owner)', { exact: true }).waitFor()
  await unitDrawer.getByLabel('Send the bill to').selectOption(successorUserId)
  await unitDrawer.getByRole('button', { name: 'Save recipient', exact: true }).click()
  await unitDrawer.getByText('Current recipient: Example Tenant (tenant)', { exact: true }).waitFor()
  await unitDrawer.getByText('Billing inputs and spaces', { exact: true }).click()
  await unitDrawer.getByLabel('Dues class').fill('RESIDENTIAL')
  await unitDrawer.getByLabel('Share weight').fill('1.25')
  await unitDrawer.getByRole('button', { name: 'Save billing inputs', exact: true }).click()
  await unitDrawer.getByText('Billing inputs saved.', { exact: true }).waitFor()
  await unitDrawer.getByLabel('Space code').fill('P-01')
  await unitDrawer.getByLabel('Space area (m²)').fill('12.5')
  await unitDrawer.getByLabel('Space rate class').fill('COVERED')
  await unitDrawer.getByRole('button', { name: 'Add space', exact: true }).click()
  await unitDrawer.getByText('Billable space added.', { exact: true }).waitFor()
  await unitDrawer.getByRole('button', { name: 'Edit P-01', exact: true }).click()
  await unitDrawer.getByLabel('Active for billing').uncheck()
  await unitDrawer.getByRole('button', { name: 'Save space', exact: true }).click()
  await unitDrawer.getByText('Space details saved.', { exact: true }).waitFor()
  await unitDrawer.getByText(/COVERED · Inactive/).waitFor()
  await unitDrawer.getByText('Unit ledger and statement', { exact: true }).click()
  await unitDrawer.getByRole('heading', { name: 'Unit A-12', exact: true }).waitFor()
  await unitDrawer.getByRole('table').getByText('Unit dues', { exact: true }).waitFor()
  await page.getByLabel('Member and role').selectOption(successorUserId + ':Owner')
  await page.getByRole('button', { name: 'Grant unit access' }).click()
  await page.getByText('Unit access granted.', { exact: true }).waitFor()
  await page.getByRole('button', { name: 'Revoke access' }).click()
  await page.getByText('Unit access revoked.', { exact: true }).waitFor()
  assert.ok(unitGrant.revokedAt)
  await page.getByLabel('Member and role').selectOption(successorUserId + ':Resident')
  await page.getByLabel('Access ends (local time)').fill('2027-01-01T12:00')
  await page.getByRole('button', { name: 'Grant unit access' }).click()
  await page.getByText('Unit access granted.', { exact: true }).waitFor()
  await unitDrawer.getByLabel('Resident account for Example Tenant').selectOption(residentGrant.id)
  await unitDrawer.getByRole('button', { name: 'Save resident billing access' }).click()
  await unitDrawer.getByText('Resident billing access linked.', { exact: true }).waitFor()
  await page.keyboard.press('Escape')
  await unitDrawer.waitFor({ state: 'hidden' })
  await page.waitForFunction(() => document.activeElement?.textContent === 'Create unit')
  await page.getByLabel('Search units').fill('unknown')
  await page.getByText('No matching units on the loaded pages.').waitFor()
  await page.getByLabel('Search units').fill('a-12')
  await page.getByRole('button', { name: 'Manage access for A-12' }).click()
  await unitDrawer.getByText('Revoked', { exact: true }).waitFor()
  await unitDrawer.getByRole('button', { name: 'Close', exact: true }).click()
  await unitDrawer.waitFor({ state: 'hidden' })
  await page.getByText('Import units and occupants from Excel', { exact: true }).click()
  const unitWorkbook = page.getByLabel('Units and occupants workbook')
  await unitWorkbook.setInputFiles({ name: 'invalid.xlsx', mimeType: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
    buffer: Buffer.from('invalid') })
  await page.getByRole('button', { name: 'Validate workbook', exact: true }).click()
  await page.getByText(/Occupants · Row 2/).waitFor()
  assert.equal(await page.getByRole('button', { name: 'Confirm import', exact: true }).count(), 0)
  const unitTemplate = page.getByRole('link', { name: 'Download the units and occupants template', exact: true })
  const unitTemplateResponse = await page.request.get(new URL(await unitTemplate.getAttribute('href'), page.url()).href)
  assert.ok(unitTemplateResponse.ok())
  const unitTemplateBytes = await unitTemplateResponse.body()
  assert.equal(unitTemplateBytes.toString('ascii', 0, 2), 'PK')
  await unitWorkbook.setInputFiles({ name: 'units-and-occupants.xlsx',
    mimeType: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet', buffer: unitTemplateBytes })
  await page.getByRole('button', { name: 'Validate workbook', exact: true }).click()
  await page.getByText(/Workbook ready to import/).waitFor()
  assert.equal(await page.getByRole('rowheader', { name: 'IMPORT-1', exact: true }).count(), 0)
  await page.getByRole('button', { name: 'Confirm import', exact: true }).click()
  await page.getByText(/Import saved/).waitFor()
  await page.getByLabel('Search units').fill('IMPORT-1')
  await page.getByRole('rowheader', { name: 'IMPORT-1', exact: true }).waitFor()
  await page.getByRole('button', { name: 'Import opening balances from Excel', exact: true }).click()
  const template = page.getByRole('link', { name: 'Download the Excel template', exact: true })
  const download = await page.request.get(new URL(await template.getAttribute('href'), page.url()).href)
  assert.ok(download.ok())
  const templateBytes = await download.body()
  assert.equal(templateBytes.toString('ascii', 0, 2), 'PK')
  await page.getByLabel('Balance date').fill('2026-11-25')
  await page.getByLabel('Excel workbook').setInputFiles({
    name: 'opening-balances.xlsx', mimeType: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet', buffer: templateBytes,
  })
  await page.getByRole('button', { name: 'Validate and stage', exact: true }).click()
  await page.getByText(/1 balance staged for sign-off/).waitFor()
  assert.equal(await page.getByRole('button', { name: 'Review A-12', exact: true }).count(), 0)
  await navigation.getByRole('button', { name: 'Billing', exact: true }).click()
  await page.getByText('Propose a rate', { exact: true }).click()
  await page.getByLabel('Rate (PHP)', { exact: true }).fill('12.34')
  await page.getByLabel('Effective from', { exact: true }).fill('2026-11-25')
  await page.getByRole('button', { name: 'Submit rate for approval' }).click()
  await page.getByText('Rate proposed for approval.', { exact: true }).waitFor()
  assert.equal(await page.getByRole('button', { name: 'Review rate' }).count(), 0)

  await navigation.getByRole('button', { name: 'Members', exact: true }).click()
  await page.getByRole('button', { name: 'Revoke membership', exact: true }).click()
  await page.getByLabel('Revocation reason').selectOption('access_revoked')
  await page.getByRole('button', { name: 'Confirm revocation' }).click()
  await page.getByText('Membership revoked.', { exact: true }).waitFor()

  await page.getByRole('button', { name: 'Settings', exact: true }).click()
  await page.getByRole('listitem').filter({ hasText: 'Enable convenience fees' })
    .getByRole('button', { name: 'Change', exact: true }).click()
  await page.getByLabel('New value').selectOption('true')
  await page.getByLabel('Reason').selectOption('board_decision')
  await page.getByRole('button', { name: 'Submit for approval' }).click()
  await page.getByText('Waiting for another officer.').waitFor()
  await navigation.getByRole('button', { name: 'Approvals', exact: true }).click()
  await page.getByText('Waiting for another officer.').waitFor()
  assert.equal(await page.getByRole('button', { name: 'Approve', exact: true }).count(), 0)
  assert.equal(await page.getByLabel(/Board resolution/).count(), 0)
  settingsOfficer = true
  await page.getByRole('button', { name: 'Change association' }).click()
  await page.getByRole('button', { name: 'Open workspace' }).click()
  assert.equal(await navigation.getByRole('button', { name: 'Approvals', exact: true }).isEnabled(), true)
  assert.equal(await navigation.getByRole('button', { name: 'Collections Planned', exact: true }).count(), 0)
  await page.getByRole('button', { name: 'View pending changes', exact: true }).click()
  await page.getByRole('heading', { name: 'Approvals', exact: true }).waitFor()
  assert.equal(await navigation.getByRole('button', { name: 'Members', exact: true }).count(), 0)
  await page.getByLabel(/Board resolution/).setInputFiles({
    name: 'synthetic-resolution.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4\n% Synthetic board resolution\n'),
  })
  await page.getByRole('button', { name: 'Approve', exact: true }).click()
  await page.getByText('Change approved.', { exact: true }).waitFor()
  await page.getByText('No setting changes awaiting approval.', { exact: true }).waitFor()
  assert.equal(settingProposal.status, 'approved')
  await navigation.getByRole('button', { name: 'Settings', exact: true }).click()
  const resolution = page.getByRole('link', { name: 'Download board resolution', exact: true })
  await resolution.waitFor()
  assert.equal(await resolution.getAttribute('href'),
    `/api/v1/associations/${association}/settings/versions/${invitation}/resolution`)
  await navigation.getByRole('button', { name: 'Billing', exact: true }).click()
  await page.getByRole('button', { name: 'Review rate', exact: true }).click()
  await page.getByLabel(/Board resolution/).setInputFiles({
    name: 'rate-resolution.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4\n% Rate resolution\n'),
  })
  await page.getByRole('button', { name: 'Approve rate', exact: true }).click()
  await page.getByText('Rate approved.', { exact: true }).waitFor()
  await page.getByRole('link', { name: 'Download board resolution', exact: true }).waitFor()
  await page.getByRole('button', { name: 'Preview dues', exact: true }).click()
  await page.getByText(/A-12 ·/).click()
  await page.getByText('Unit A-12', { exact: true }).waitFor()

  settingsOfficer = false
  await page.getByRole('button', { name: 'Change association' }).click()
  await page.getByRole('button', { name: 'Open workspace' }).click()
  await navigation.getByRole('button', { name: 'Settings', exact: true }).click()
  await page.getByRole('heading', { name: 'Role permissions' }).waitFor()
  await page.getByLabel('Days to preview').waitFor()
  assert.equal(await page.getByLabel('Days to preview').inputValue(), '365')
  await page.getByRole('button', { name: 'Preview retention' }).click()
  await page.getByText('Eligible for removal · 4 passes, 3 entries, 3 exits.').waitFor()
  await page.getByText('Older open visits kept · 2.').waitFor()
  if (screenshotDirectory) {
    const visitorRecords = page.locator('.settings-groups > section').filter({
      has: page.getByRole('heading', { name: 'Visitor records', exact: true }),
    })
    await visitorRecords.screenshot({ path: resolve(screenshotDirectory, 'gate-retention-settings.png'), animations: 'disabled' })
    await page.setViewportSize({ width: 1280, height: 800 })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await visitorRecords.screenshot({ path: resolve(screenshotDirectory, 'gate-retention-settings-dark.png'), animations: 'disabled' })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.setViewportSize({ width: 390, height: 844 })
  }
  const auditPermission = page.getByRole('listitem').filter({ hasText: 'Board member · Read audit history' })
  await auditPermission.getByText('Blocked', { exact: true }).waitFor()
  await auditPermission.getByRole('button', { name: 'Change', exact: true }).click()
  await page.getByLabel('New value').selectOption({ label: 'Allowed' })
  await page.getByLabel('Reason').selectOption('board_decision')
  await page.getByRole('button', { name: 'Submit for approval' }).click()
  await page.getByText('Waiting for another officer.').waitFor()
  assert.equal(permissionProposal.status, 'pending')

  await page.getByRole('button', { name: 'Copy settings from a template' }).click()
  await page.getByLabel('Template source').selectOption('condominium')
  await page.getByRole('button', { name: 'Review template' }).click()
  await page.getByRole('heading', { name: 'Differences from Condominium defaults' }).waitFor()
  await page.getByRole('checkbox', { name: /Unit label/ }).check()
  await page.getByLabel('Copy reason').selectOption('board_decision')
  await page.getByRole('button', { name: 'Copy selected settings' }).click()
  await page.getByText('1 setting copied.', { exact: true }).waitFor()

  settingsOfficer = true
  await page.getByRole('button', { name: 'Change association' }).click()
  await page.getByRole('button', { name: 'Open workspace' }).click()
  await navigation.getByRole('button', { name: 'Approvals', exact: true }).click()
  await page.getByRole('button', { name: 'Decline', exact: true }).click()
  await page.getByText('Change declined.', { exact: true }).waitFor()
  assert.equal(permissionProposal.status, 'rejected')
  settingsOfficer = false

  signedIn = false
  await page.goto(link)
  await page.getByRole('heading', { name: 'Accept your invitation' }).waitFor()
  assert.equal(new URL(page.url()).hash, '')
  await page.getByLabel('Invited username').fill('test-member')
  await page.getByLabel('Create a password').fill('Synthetic-Password-29!')
  await page.getByRole('checkbox', { name: 'I acknowledge the privacy notice.' }).check()
  await page.getByRole('button', { name: 'Accept invitation' }).click()
  await page.getByLabel('Username', { exact: true }).fill('test-member')
  await page.getByLabel('Password', { exact: true }).fill('Synthetic-Password-29!')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await page.getByLabel('Confirm your password').fill('Synthetic-Password-29!')
  await page.getByRole('button', { name: 'Show setup key' }).click()
  await page.getByLabel('Authenticator code').fill('123456')
  await page.getByRole('button', { name: 'Enable MFA' }).click()
  await page.getByRole('heading', { name: 'Invitation accepted' }).waitFor()
  assert.ok(issued && enrolled && completedMfa)
  assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)
  signedIn = false
  await page.reload()
  await page.getByRole('button', { name: 'Recover your account' }).click()
  await page.getByLabel('What do you need to recover?').selectOption('mfa')
  await page.getByLabel('Username', { exact: true }).fill('test-member')
  await page.getByLabel('Recovery code').fill('b'.repeat(64))
  await page.getByLabel('Current password').fill('Synthetic-Password-29!')
  await page.getByRole('button', { name: 'Reset authenticator' }).click()
  await page.getByRole('heading', { name: 'Recovery complete' }).waitFor()
  assert.ok(recovered)

  boundTenant = association
  signedIn = true
  await page.goto(origin + '/onboarding/?association=' + successorUserId)
  auditOfficer = true
  await page.getByRole('button', { name: 'Open workspace' }).click()
  assert.equal(await navigation.getByRole('button', { name: 'Reports', exact: true }).isEnabled(), true)
  assert.equal(await navigation.getByRole('button', { name: 'Dashboard', exact: true }).count(), 0)
  assert.equal(await page.getByRole('button', { name: 'Open delinquency report', exact: true }).count(), 0)
  assert.equal(await page.getByRole('button', { name: 'Open good-standing report', exact: true }).count(), 0)
  assert.equal(await page.getByRole('button', { name: 'Open member list', exact: true }).count(), 0)
  await page.getByRole('button', { name: 'View annual activity', exact: true }).click()
  await page.getByRole('row', { name: /November.*₱130.00.*₱125.00.*₱55.00/ }).waitFor()
  await page.getByRole('row', { name: /Security.*Operating.*₱55.00/ }).waitFor()
  const reportDownload = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Export collections CSV' }).click()
  assert.equal((await reportDownload).suggestedFilename(), 'collections-2026.csv')
  await page.getByLabel('Calendar year').fill('2025')
  await page.getByRole('button', { name: 'View year' }).click()
  await page.getByText('Activity through 2025-12-31').waitFor()
  await page.getByRole('dialog', { name: 'Annual financial activity', exact: true }).getByRole('button', { name: 'Close', exact: true }).click()
  await page.getByRole('button', { name: 'Open board pack' }).click()
  const boardPack = page.getByRole('dialog', { name: 'Monthly board pack', exact: true })
  await boardPack.getByLabel('Reporting month').fill('2025-11')
  const packDownload = page.waitForEvent('download')
  await boardPack.getByRole('button', { name: 'Download PDF', exact: true }).click()
  assert.equal((await packDownload).suggestedFilename(), 'board-pack-2025-11.pdf')
  await boardPack.getByText('Board pack downloaded.', { exact: true }).waitFor()
  await boardPack.getByRole('button', { name: 'Close', exact: true }).click()
  await page.getByRole('button', { name: 'Open exceptions report' }).click()
  const recordedExceptions = page.getByRole('region', { name: 'Recorded exceptions', exact: true })
  await recordedExceptions.getByRole('row', { name: /Penalty waived.*A-12/ }).waitFor()
  await page.getByRole('button', { name: 'Load more exceptions' }).click()
  await recordedExceptions.getByRole('row', { name: /Dues reversed.*A-12/ }).waitFor()
  await page.getByLabel('Exception type', { exact: true }).selectOption('settings')
  await page.getByLabel('From', { exact: true }).fill('2026-11-01')
  await page.getByRole('button', { name: 'Apply filters' }).click()
  await recordedExceptions.getByRole('row', { name: /Setting approved.*billing.grace_days.*Effective/ }).waitFor()
  assert.equal(await recordedExceptions.getByText('Penalty waived', { exact: true }).count(), 0)
  await page.keyboard.press('Escape')
  await page.getByRole('button', { name: 'Open exceptions report' }).waitFor()
  await navigation.getByRole('button', { name: 'Audit log', exact: true }).click()
  await page.getByText('association insert', { exact: true }).waitFor()
  await page.getByRole('columnheader', { name: 'Who', exact: true }).waitFor()
  await page.getByRole('cell', { name: outgoingUserId, exact: true }).waitFor()
  await page.getByLabel('Search loaded events').fill('A-12')
  await page.getByText('No matching events on the loaded pages.', { exact: true }).waitFor()
  await page.getByRole('button', { name: 'Load more audit events', exact: true }).click()
  await page.getByText('unit insert', { exact: true }).waitFor()
  assert.equal(await page.getByText('association insert', { exact: true }).count(), 0)
  assert.equal(await navigation.getByRole('button', { name: 'Settings', exact: true }).count(), 0)
  assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)
  await page.getByRole('button', { name: 'Back to association tools' }).click()
  assert.equal(await page.getByLabel('Association UUID').count(), 0)
  otherRole = 'BoardMember'
  await page.getByRole('button', { name: 'Open workspace' }).click()
  await navigation.getByRole('button', { name: 'Reports', exact: true }).click()
  await page.getByRole('heading', { name: 'Reports', exact: true }).waitFor()
  assert.equal(await page.locator('.report-grid').evaluate(node => getComputedStyle(node).gridTemplateColumns.split(' ').length), 1)
  await capture('reports-mobile')
  if (screenshotDirectory) {
    await page.setViewportSize({ width: 1330, height: 820 })
    assert.equal(await page.locator('.report-grid').evaluate(node => getComputedStyle(node).gridTemplateColumns.split(' ').length), 3)
    await capture('reports')
  }
  await page.getByRole('button', { name: 'Open delinquency report', exact: true }).click()
  const delinquencyReport = page.getByRole('dialog', { name: 'Delinquency report', exact: true })
  await delinquencyReport.getByRole('row', { name: /A-12.*2.*₱350.00.*₱350.00/ }).waitFor()
  await capture('delinquency-report')
  await page.setViewportSize({ width: 390, height: 844 })
  assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)
  await delinquencyReport.getByRole('button', { name: 'Close', exact: true }).click()
  if (screenshotDirectory) await page.setViewportSize({ width: 1330, height: 820 })
  await page.getByRole('button', { name: 'Open good-standing report', exact: true }).click()
  const standingReport = page.getByRole('dialog', { name: 'Members in good standing', exact: true })
  await standingReport.getByText('3 of 4', { exact: true }).waitFor()
  const goodStandingUnits = standingReport.getByRole('list', { name: 'Units in good financial standing' })
  assert.equal(await goodStandingUnits.getByRole('listitem').count(), 3)
  await capture('good-standing-report')
  await page.setViewportSize({ width: 390, height: 844 })
  await standingReport.getByLabel('Find a unit code').fill(' b-0 ')
  await goodStandingUnits.getByText('B-04', { exact: true }).waitFor()
  assert.equal(await goodStandingUnits.getByRole('listitem').count(), 1)
  await standingReport.getByLabel('Find a unit code').fill('A-12')
  await standingReport.getByText('No unit codes match your search.').waitFor()
  await standingReport.getByRole('button', { name: 'Close', exact: true }).click()
  await page.getByRole('button', { name: 'Open member list', exact: true }).click()
  const memberRoster = page.getByRole('dialog', { name: 'Member list for DHSUD', exact: true })
  const memberDownload = page.waitForEvent('download')
  await memberRoster.getByRole('button', { name: 'Download draft CSV', exact: true }).click()
  assert.equal((await memberDownload).suggestedFilename(), 'dhsud-member-list-draft-2026-11-25.csv')
  await memberRoster.getByText('Member list downloaded.', { exact: true }).waitFor()
  await memberRoster.getByRole('button', { name: 'Save roster reference', exact: true }).click()
  await memberRoster.getByText('Roster reference saved.', { exact: true }).waitFor()
  const [referenceRoster] = await Promise.all([page.waitForEvent('download'),
    memberRoster.getByRole('button', { name: 'Download reference CSV', exact: true }).click()])
  assert.equal(referenceRoster.suggestedFilename(), 'hoa-roster-reference-2026-11-25.csv')
  await memberRoster.getByRole('button', { name: 'Record signed roster', exact: true }).click()
  await memberRoster.getByLabel('Secretary name').fill('Ada Secretary')
  await memberRoster.getByLabel('President name').fill('Ben President')
  await memberRoster.getByLabel('Signed master list PDF').setInputFiles({ name: 'signed-roster.pdf', mimeType: 'application/pdf',
    buffer: Buffer.from('%PDF-1.4\n% synthetic signed roster\n%%EOF') })
  await memberRoster.getByRole('button', { name: 'Save signed roster', exact: true }).click()
  await memberRoster.getByText('Signed roster recorded.', { exact: true }).waitFor()
  if (screenshotDirectory) {
    await page.setViewportSize({ width: 1330, height: 900 })
    await capture('certified-member-roster')
    await page.setViewportSize({ width: 390, height: 844 })
  }
  const [certifiedRoster] = await Promise.all([page.waitForEvent('download'),
    memberRoster.getByRole('button', { name: 'Download signed roster PDF', exact: true }).click()])
  assert.equal(certifiedRoster.suggestedFilename(), 'hoa-certified-roster-2026-11-25.pdf')
  await memberRoster.getByRole('button', { name: 'Close', exact: true }).click()
  await navigation.getByRole('button', { name: 'Compliance calendar', exact: true }).click()
  await page.getByRole('heading', { name: 'Compliance calendar', exact: true }).waitFor()
  await page.getByRole('button', { name: 'Add deadline', exact: true }).click()
  await page.getByLabel('Deadline name').fill('Review registration documents')
  await page.getByLabel('Responsible officer or team').fill('Board secretary')
  await page.getByLabel('Email recipients', { exact: true }).selectOption('BoardMember')
  await page.getByLabel('Due date', { exact: true }).fill('2026-12-01')
  await page.getByRole('button', { name: 'Save deadline', exact: true }).click()
  await page.getByText('Deadline saved.', { exact: true }).waitFor()
  await page.getByRole('button', { name: 'Complete Review registration documents', exact: true }).click()
  await page.getByText('No open deadlines.', { exact: true }).waitFor()
  await page.getByLabel('Show completed', { exact: true }).check()
  await page.getByRole('button', { name: 'Reopen Review registration documents', exact: true }).click()
  await page.getByText('Deadline reopened.', { exact: true }).waitFor()
  await page.getByRole('button', { name: 'Complete Review registration documents', exact: true }).waitFor()
  await page.getByText('Board secretary · Regulatory', { exact: true }).waitFor()
  await page.getByText('Email recipients · Board members', { exact: true }).waitFor()
  await page.getByText('Compliance email', { exact: true }).click()
  await page.getByLabel('Compliance email address').fill('officer@example.test')
  await page.getByRole('button', { name: 'Send verification code', exact: true }).click()
  await page.getByLabel('Email verification code').fill('C'.repeat(32))
  await page.getByRole('button', { name: 'Verify compliance email', exact: true }).click()
  await page.getByText('Compliance email verified.', { exact: true }).waitFor()
  if (screenshotDirectory) {
    await page.setViewportSize({ width: 1330, height: 820 })
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('compliance-calendar')
    await page.setViewportSize({ width: 390, height: 844 })
  }
  await navigation.getByRole('button', { name: 'Transparency page', exact: true }).click()
  const memberDocuments = page.getByRole('region', { name: 'Published association documents' })
  await memberDocuments.getByRole('button', { name: 'Publish document', exact: true }).click()
  await memberDocuments.getByLabel('Document title').fill('Approved 2027 budget')
  await memberDocuments.getByLabel('Category', { exact: true }).selectOption('Budget')
  await memberDocuments.getByLabel(/PDF file/).setInputFiles({
    name: 'budget.pdf', mimeType: 'application/pdf', buffer: Buffer.from(transparencyPdf),
  })
  await memberDocuments.getByRole('checkbox', { name: /board approved this copy/ }).check()
  await memberDocuments.getByRole('button', { name: 'Publish PDF', exact: true }).click()
  await memberDocuments.getByText('Document published.', { exact: true }).waitFor()
  await memberDocuments.getByRole('button', { name: 'Withdraw Approved 2027 budget', exact: true }).click()
  await memberDocuments.getByRole('button', { name: 'Confirm withdrawal', exact: true }).click()
  await memberDocuments.getByText('Document withdrawn.', { exact: true }).waitFor()
  await memberDocuments.getByText('Approved 2027 budget', { exact: true }).waitFor({ state: 'hidden' })
  await navigation.getByRole('button', { name: 'Announcements', exact: true }).click()
  const announcementFeed = page.getByRole('region', { name: 'Association announcements', exact: true })
  await page.getByRole('button', { name: 'New announcement', exact: true }).click()
  const announcementEditor = page.getByRole('dialog', { name: 'New announcement', exact: true })
  await announcementEditor.getByLabel('Title', { exact: true }).fill('Lobby repainting')
  await announcementEditor.getByLabel('Message', { exact: true }).fill('The lobby will reopen tomorrow.')
  await announcementEditor.getByRole('button', { name: 'Publish in app', exact: true }).click()
  await announcementFeed.getByRole('heading', { name: 'Lobby repainting', exact: true }).waitFor()
  await page.getByRole('button', { name: 'Emergency notice', exact: true }).click()
  const emergencyEditor = page.getByRole('dialog', { name: 'Publish an emergency notice', exact: true })
  await emergencyEditor.getByLabel('Title', { exact: true }).fill('Water service interruption')
  await emergencyEditor.getByLabel('Message', { exact: true }).fill('Check the association office for the next update.')
  await emergencyEditor.getByRole('checkbox', { name: /confirm this is an emergency notice/ }).check()
  await emergencyEditor.getByRole('button', { name: 'Publish in app', exact: true }).click()
  await announcementFeed.getByText('Emergency', { exact: true }).waitFor()
  await announcementFeed.getByRole('button', { name: 'Review email delivery for Water service interruption', exact: true }).click()
  const emailReview = announcementFeed.getByRole('region', { name: 'Email delivery for Water service interruption' })
  await emailReview.getByText('1 ready to email', { exact: false }).waitFor()
  await emailReview.getByRole('button', { name: 'Send email batch', exact: true }).click()
  await emailReview.getByText('1 submitted to relay', { exact: false }).waitFor()
  if (screenshotDirectory) {
    await page.setViewportSize({ width: 1330, height: 900 })
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('announcement-email')
    await page.setViewportSize({ width: 390, height: 844 })
  }
  await emailReview.getByRole('button', { name: 'Close email review', exact: true }).click()
  await announcementFeed.getByRole('button', { name: 'Review SMS delivery for Lobby repainting', exact: true }).click()
  const optionalSmsReview = announcementFeed.getByRole('region', { name: 'SMS delivery for Lobby repainting' })
  await optionalSmsReview.getByText(/opted in to community updates/).waitFor()
  await optionalSmsReview.getByText('SMS delivery is currently unavailable.', { exact: true }).waitFor()
  assert.equal(await optionalSmsReview.getByRole('button', { name: 'Send SMS batch' }).isDisabled(), true)
  await announcementFeed.getByRole('button', { name: 'Review SMS delivery for Water service interruption', exact: true }).click()
  const emergencySmsReview = announcementFeed.getByRole('region', { name: 'SMS delivery for Water service interruption' })
  await emergencySmsReview.getByText('2 ready to text', { exact: false }).waitFor()
  await emergencySmsReview.getByRole('button', { name: 'Send SMS batch', exact: true }).click()
  await emergencySmsReview.getByText('2 submitted to gateway', { exact: false }).waitFor()
  assert.equal(await emergencySmsReview.getByRole('button', { name: 'Send SMS batch' }).isDisabled(), true)
  if (screenshotDirectory) {
    await page.setViewportSize({ width: 1330, height: 900 })
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('announcement-sms')
    await page.setViewportSize({ width: 390, height: 960 })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.evaluate(() => window.scrollTo(0, 0))
    await page.screenshot({ path: resolve(screenshotDirectory, 'announcement-sms-mobile.png'), fullPage: true, animations: 'disabled' })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.setViewportSize({ width: 390, height: 844 })
  }
  await emergencySmsReview.getByRole('button', { name: 'Close SMS review' }).click()
  await announcementFeed.getByRole('button', { name: 'Withdraw Pool maintenance', exact: true }).click()
  await announcementFeed.getByRole('button', { name: 'Confirm withdrawal', exact: true }).click()
  await announcementFeed.getByRole('heading', { name: 'Pool maintenance', exact: true }).waitFor({ state: 'hidden' })
  await page.getByRole('button', { name: 'Back to association tools' }).click()
  for (const [role, item, live, hidden] of [
    ['Treasurer', 'Maintenance Planned', 'Billing', 'Approvals'],
    ['PropertyManager', null, 'Units and members', 'All associations'],
    ['Owner', null, 'Home', 'Audit log'],
    ['Resident', null, 'Home', 'Audit log'],
    ['Guard', null, 'Main gate', 'Statement Planned'],
  ]) {
    otherRole = role
    await page.getByRole('button', { name: 'Open workspace' }).click()
    if (item) assert.equal(await navigation.getByRole('button', { name: item, exact: true }).isDisabled(), true)
    assert.equal(await navigation.getByRole('button', { name: hidden, exact: true }).count(), 0)
    if (live) assert.equal(await navigation.getByRole('button', { name: live, exact: true }).isEnabled(), true)
    else await page.getByText('The tools for this workspace are planned.', { exact: true }).waitFor()
    if (role === 'Resident') {
      assert.equal(await navigation.getByRole('button', { name: 'Transparency page', exact: true }).count(), 0)
      await page.getByRole('heading', { name: 'Resident home', exact: true }).waitFor()
      assert.equal(await page.getByRole('region', { name: /^Where the dues went/ }).count(), 0)
      await page.getByRole('button', { name: 'View statement', exact: true }).click()
      await page.getByText('Lease balance as of 2026-11-25', { exact: true }).waitFor()
      await page.getByRole('button', { name: 'Upload deposit slip', exact: true }).waitFor()
      assert.equal(await page.getByText('Opening balance', { exact: true }).count(), 0)
      const yearEnd = page.getByRole('region', { name: 'Year-end summary' })
      await yearEnd.getByText(/Your summary covers your lease period/).waitFor()
      assert.equal(await yearEnd.getByLabel('Summary year').getAttribute('min'), '2026')
      const leaseFile = page.waitForEvent('download')
      await yearEnd.getByRole('button', { name: 'Download year-end summary (CSV)' }).click()
      const receivedLeaseFile = await leaseFile
      assert.equal(receivedLeaseFile.suggestedFilename(), 'year-end-statement-2026.csv')
      assert.match(await readFile((await receivedLeaseFile.path()), 'utf8'), /Period start \(PH\),2026-11-25/)
      await navigation.getByRole('button', { name: 'Profile', exact: true }).click()
      await page.getByText('No linked units', { exact: true }).waitFor()
      await page.getByText('No verified mobile', { exact: true }).waitFor()
      await page.getByText('No verified email', { exact: true }).waitFor()
      const mobileSection = page.getByRole('region', { name: 'Association mobile number' })
      await mobileSection.getByText('SMS verification is currently unavailable.', { exact: true }).waitFor()
      assert.equal(await mobileSection.getByRole('button', { name: 'Send SMS code' }).count(), 0)
      residentHasHomeUnit = false
      await navigation.getByRole('button', { name: 'Home', exact: true }).click()
      await page.getByText('No units are available for statements.', { exact: true }).waitFor()
      assert.equal(await page.getByRole('button', { name: 'View statement', exact: true }).count(), 0)
      residentHasHomeUnit = true
    }
    if (role === 'Owner') {
      const home = navigation.getByRole('button', { name: 'Home', exact: true })
      const amountDue = page.getByRole('region', { name: 'Amount due' })
      await page.getByRole('heading', { name: 'Resident home', exact: true }).waitFor()
      await amountDue.getByRole('button', { name: 'Retry balance' }).click()
      await amountDue.getByText('₱482.50', { exact: true }).waitFor()
      await amountDue.getByRole('button', { name: 'Review online payment', exact: true }).click()
      const checkout = page.getByRole('dialog').filter({ has: page.getByLabel('Payment amount (PHP)') })
      const paymentAmount = checkout.getByLabel('Payment amount (PHP)')
      assert.equal(await paymentAmount.inputValue(), '482.50')
      await paymentAmount.fill('500')
      await checkout.getByRole('button', { name: 'Update amount', exact: true }).click()
      await checkout.getByRole('alert').filter({ hasText: /within your current balance/ }).waitFor()
      await paymentAmount.fill('250')
      await checkout.getByRole('button', { name: 'Update amount', exact: true }).click()
      await checkout.getByRole('radio', { name: /QR Ph/ }).check()
      await checkout.getByRole('button', { name: 'Review payment and fee', exact: true }).click()
      const reviewPayment = page.getByRole('dialog', { name: 'Review payment and fee' })
      await reviewPayment.getByText('₱250.00', { exact: true }).waitFor()
      await reviewPayment.getByText('₱4.50', { exact: true }).waitFor()
      await reviewPayment.getByText('₱254.50', { exact: true }).waitFor()
      await reviewPayment.getByRole('button', { name: 'Accept and open test checkout', exact: true }).click()
      await reviewPayment.getByText('Test checkout is ready. Payment verification is pending.', { exact: true }).waitFor()
      assert.equal(await reviewPayment.getByRole('link', { name: 'Continue to PayMongo sandbox' }).getAttribute('href'),
        'https://checkout.paymongo.com/cs_synthetic')
      if (screenshotDirectory) {
        await page.setViewportSize({ width: 1330, height: 900 })
        await page.evaluate(() => window.scrollTo(0, 0))
        await capture('paymongo-sandbox-checkout')
        await page.setViewportSize({ width: 390, height: 844 })
        await capture('paymongo-sandbox-checkout-mobile')
      }
      await reviewPayment.getByRole('button', { name: 'Close', exact: true }).click()
      await page.goto(origin + '/onboarding/?association=' + association + '&sandboxUnit=' + unit.id + '&sandboxAttempt=' + sandboxAttempt)
      await page.getByRole('region', { name: 'PayMongo sandbox return' })
        .getByText('Test checkout is ready. Payment verification is pending.', { exact: true }).waitFor()
      await page.getByRole('button', { name: 'Refresh checkout status' }).click()
      const sandboxReturn = page.getByRole('region', { name: 'PayMongo sandbox return' })
      await sandboxReturn.getByRole('heading', { name: 'Sandbox payment acknowledgment' }).waitFor()
      await sandboxReturn.getByText('₱254.50', { exact: true }).waitFor()
      await sandboxReturn.getByText('Reference ' + sandboxAttempt, { exact: true }).waitFor()
      await amountDue.getByText('₱482.50', { exact: true }).waitFor()
      if (screenshotDirectory) {
        await page.setViewportSize({ width: 1330, height: 900 })
        await page.evaluate(() => window.scrollTo(0, 0))
        await capture('paymongo-sandbox-acknowledgment')
        await page.setViewportSize({ width: 390, height: 844 })
        await sandboxReturn.screenshot({ path: resolve(screenshotDirectory, 'paymongo-sandbox-acknowledgment-mobile.png') })
      }
      await page.getByRole('button', { name: 'Dismiss checkout status' }).click()
      assert.equal(new URL(page.url()).searchParams.has('sandboxAttempt'), false)
      await page.getByRole('region', { name: 'Where the dues went in 2026' }).getByText('Security', { exact: true }).waitFor()
      const homeNotices = page.getByRole('region', { name: 'Recent announcements' })
      await homeNotices.getByRole('heading', { name: /Water service interruption/ }).waitFor()
      await homeNotices.getByRole('button', { name: 'View all announcements' }).click()
      await page.getByRole('heading', { name: 'Announcements', exact: true }).waitFor()
      await home.click()
      await amountDue.getByRole('button', { name: 'View statement', exact: true }).click()
      await page.getByRole('heading', { name: 'Statement of account', exact: true }).waitFor()
      await page.getByRole('button', { name: 'Open delivered statement for A-12 due 2026-11-25' }).click()
      await page.getByRole('heading', { name: 'Unit A-12', exact: true }).waitFor()
      assert.equal(await page.getByRole('button', { name: 'Record cash or check', exact: true }).count(), 0)
      const yearEnd = page.getByRole('region', { name: 'Year-end summary' })
      const summaryYear = yearEnd.getByLabel('Summary year')
      assert.equal(await summaryYear.inputValue(), '2026')
      await summaryYear.fill('2025')
      const downloadYearEnd = yearEnd.getByRole('button', { name: 'Download year-end summary (CSV)' })
      await downloadYearEnd.click()
      await yearEnd.getByRole('alert').waitFor()
      const annualFile = page.waitForEvent('download')
      await downloadYearEnd.click()
      const receivedAnnualFile = await annualFile
      assert.equal(receivedAnnualFile.suggestedFilename(), 'year-end-statement-2025.csv')
      assert.match(await readFile((await receivedAnnualFile.path()), 'utf8'), /Closing balance \(PHP\),9\.84/)
      if (screenshotDirectory) {
        await page.setViewportSize({ width: 1330, height: 920 })
        await yearEnd.scrollIntoViewIfNeeded()
        await page.evaluate(() => document.activeElement?.blur())
        await capture('resident-year-end-summary')
        await page.setViewportSize({ width: 390, height: 960 })
        await page.getByRole('button', { name: 'Dark mode' }).click()
        await yearEnd.scrollIntoViewIfNeeded()
        await capture('resident-year-end-summary-mobile')
        await page.getByRole('button', { name: 'Dark mode' }).click()
        await page.setViewportSize({ width: 390, height: 844 })
      }
      const plan = page.getByRole('region', { name: 'Payment plan', exact: true })
      await plan.getByText('Installment schedule', { exact: true }).click()
      await plan.getByText('2027-02-01', { exact: true }).waitFor()
      assert.equal(await plan.getByRole('button', { name: 'Accept payment plan' }).isDisabled(), true)
      await plan.getByLabel('I agree to the installment amounts and due dates.').check()
      await plan.getByRole('button', { name: 'Accept payment plan' }).click()
      await plan.getByText('Payment plan accepted.', { exact: true }).waitFor()
      await plan.getByText('Paid toward plan', { exact: true }).waitFor()
      await plan.getByText('₱64.01', { exact: true }).waitFor()
      await page.getByText('Balance as of 2026-11-25', { exact: true }).waitFor()
      await page.getByText('Posted penalties', { exact: true }).waitFor()
      await page.getByRole('button', { name: 'Load more charges', exact: true }).click()
      await page.getByRole('row', { name: /Dues · P-01/ })
        .getByRole('button', { name: 'Dispute P-01 due 2026-11-25' }).click()
      const disputeDialog = page.getByRole('dialog', { name: 'Dispute a charge' })
      await disputeDialog.getByLabel('What should the board know?').fill('Please check the parking rate.')
      await disputeDialog.getByRole('button', { name: 'Send to the board' }).click()
      await page.getByText('Dispute sent to the board.', { exact: true }).waitFor()
      await page.getByRole('button', { name: 'Load more charges', exact: true }).click()
      await page.getByText('Dispute open', { exact: true }).waitFor()
      await page.getByText('Late penalty estimate', { exact: true }).click()
      const breakdown = page.getByRole('region', { name: 'Late penalty breakdown' })
      await breakdown.getByRole('row', { name: /P-01.*₱2.34.*₱0.00.*Paused for dispute/ }).waitFor()
      await page.getByText(/5% monthly rate · 4-day grace period/).waitFor()
      await home.click()
      await amountDue.getByText('1 open charge dispute', { exact: true }).waitFor()
      await amountDue.getByRole('button', { name: 'Load more units', exact: true }).click()
      const balanceUnit = amountDue.getByLabel('Unit for balance', { exact: true })
      await balanceUnit.selectOption({ label: 'IMPORT-1' })
      await amountDue.getByText('Credit balance of ₱2.50', { exact: true }).waitFor()
      assert.equal(await amountDue.getByRole('button', { name: 'Upload deposit slip' }).count(), 0)
      assert.equal(await amountDue.getByRole('button', { name: 'Review online payment' }).count(), 0)
      await balanceUnit.selectOption({ label: 'A-12' })
      await amountDue.getByText('1 open charge dispute', { exact: true }).waitFor()
      if (screenshotDirectory) {
        await page.setViewportSize({ width: 1330, height: 920 })
        await page.evaluate(async () => { await document.fonts.ready; document.activeElement?.blur(); window.scrollTo(0, 0) })
        await page.screenshot({ path: resolve(screenshotDirectory, 'resident-home.png'), fullPage: true, animations: 'disabled' })
        await page.setViewportSize({ width: 390, height: 1060 })
        await page.getByRole('button', { name: 'Dark mode' }).click()
        await page.evaluate(() => window.scrollTo(0, 0))
        await page.screenshot({ path: resolve(screenshotDirectory, 'resident-home-mobile.png'), fullPage: true, animations: 'disabled' })
        await page.getByRole('button', { name: 'Dark mode' }).click()
        await page.setViewportSize({ width: 390, height: 844 })
      }
      assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)
      await amountDue.getByRole('button', { name: 'Upload deposit slip', exact: true }).click()
      await page.getByRole('heading', { name: 'Unit A-12', exact: true }).waitFor()
      await page.getByLabel('Amount deposited (PHP)').fill('2.25')
      await page.getByLabel('Bank or provider').fill('BPI')
      await page.getByLabel('Deposit reference').fill('BANK-02')
      await page.getByLabel('Deposit slip (PNG or JPEG, up to 2 MB)').setInputFiles({
        name: 'deposit.png', mimeType: 'image/png', buffer: depositProof,
      })
      await page.getByRole('button', { name: 'Submit deposit slip', exact: true }).click()
      await page.getByText('Deposit slip submitted for review.', { exact: true }).waitFor()
      await page.getByRole('row', { name: /BANK-02.*Pending/ }).waitFor()
      await page.getByText('Billing email', { exact: true }).click()
      await page.getByLabel('Billing email address').fill('payer@example.test')
      await page.getByRole('button', { name: 'Send verification code' }).click()
      await page.getByLabel('Email verification code').fill('A'.repeat(32))
      await page.getByRole('button', { name: 'Verify billing email', exact: true }).click()
      await page.getByText('Billing email verified.', { exact: true }).waitFor()
      await navigation.getByRole('button', { name: 'Announcements', exact: true }).click()
      await announcementFeed.getByRole('heading', { name: 'Water service interruption', exact: true }).waitFor()
      await announcementFeed.getByText('Emergency', { exact: true }).waitFor()
      assert.equal(await page.getByRole('button', { name: 'New announcement', exact: true }).count(), 0)
      assert.equal(await announcementFeed.getByRole('button', { name: /Review email delivery for/ }).count(), 0)
      assert.equal(await announcementFeed.getByRole('button', { name: /Review SMS delivery for/ }).count(), 0)
      assert.equal(await announcementFeed.getByRole('heading', { name: 'Pool maintenance', exact: true }).count(), 0)
      if (screenshotDirectory) {
        await page.setViewportSize({ width: 1330, height: 820 })
        await page.evaluate(() => window.scrollTo(0, 0))
        await capture('announcements')
        await page.setViewportSize({ width: 390, height: 844 })
      }
      await navigation.getByRole('button', { name: 'Transparency page', exact: true }).click()
      await page.getByRole('heading', { name: 'Where the dues went', exact: true }).waitFor()
      await page.getByText('75%', { exact: true }).waitFor()
      await page.getByText('3 of 4 assessed units have no outstanding balance.').waitFor()
      await page.getByText('Security', { exact: true }).waitFor()
      await page.getByText('80%', { exact: true }).waitFor()
      await memberDocuments.getByText('2025 annual financial statement', { exact: true }).waitFor()
      assert.equal(await memberDocuments.getByRole('button', { name: 'Publish document', exact: true }).count(), 0)
      const documentDownload = page.waitForEvent('download')
      await memberDocuments.getByRole('button', { name: 'Download PDF for 2025 annual financial statement', exact: true }).click()
      assert.equal((await documentDownload).suggestedFilename(), 'annual-financial-statement.pdf')
      assert.equal(await page.getByText('A-12', { exact: true }).count(), 0)
      assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)
      assert.equal(await page.locator('.transparency-chart span').first().evaluate(node => getComputedStyle(node).flexGrow), '0.8')
      if (screenshotDirectory) {
        await page.setViewportSize({ width: 1330, height: 820 })
        await page.evaluate(() => window.scrollTo(0, 0))
        await capture('member-transparency')
        await page.setViewportSize({ width: 390, height: 844 })
      }
      const profileNavigation = navigation.getByRole('button', { name: 'Profile', exact: true })
      await profileNavigation.click()
      await page.getByRole('button', { name: 'Retry profile' }).click()
      await page.getByRole('heading', { name: 'My profile and privacy', exact: true }).waitFor()
      await page.getByText('A-12, B-04', { exact: true }).waitFor()
      await page.getByText('••• 4821', { exact: true }).waitFor()
      await page.getByText('r•••@example.test', { exact: true }).waitFor()
      const mobileSection = page.getByRole('region', { name: 'Association mobile number' })
      const smsAlerts = mobileSection.getByRole('switch', { name: 'Statement SMS alerts' })
      assert.equal(await smsAlerts.isDisabled(), true)
      const mobileInput = mobileSection.getByLabel('Philippine mobile number')
      await mobileInput.fill('09170005726')
      await mobileSection.getByRole('button', { name: 'Send SMS code' }).click()
      await mobileSection.getByText('Verification code sent. It expires in 10 minutes.', { exact: true }).waitFor()
      assert.equal(await mobileInput.inputValue(), '')
      const smsCode = mobileSection.getByLabel('SMS verification code for ••• 5726')
      await smsCode.fill('11111111')
      await mobileSection.getByRole('button', { name: 'Verify mobile number' }).click()
      await mobileSection.getByRole('alert').waitFor()
      await smsCode.fill('38170562')
      await mobileSection.getByRole('button', { name: 'Verify mobile number' }).click()
      await mobileSection.getByText('Verified mobile ••• 5726', { exact: true }).waitFor()
      assert.equal(await smsAlerts.getAttribute('aria-checked'), 'false')
      await smsAlerts.click()
      await mobileSection.getByText('Statement SMS alerts enabled.', { exact: true }).waitFor()
      assert.equal(await smsAlerts.getAttribute('aria-checked'), 'true')
      const preferences = page.getByRole('region', { name: 'Communication preferences' })
      const community = preferences.getByRole('switch', { name: 'Community events and promos' })
      assert.equal(await community.getAttribute('aria-checked'), 'false')
      await community.click()
      await page.getByRole('main').getByRole('alert').waitFor()
      assert.equal(await community.getAttribute('aria-checked'), 'false')
      await community.click()
      await page.getByText('Community updates enabled.', { exact: true }).waitFor()
      assert.equal(await community.getAttribute('aria-checked'), 'true')
      await preferences.getByText('Always on', { exact: true }).waitFor()
      assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)
      if (screenshotDirectory) {
        await page.setViewportSize({ width: 1330, height: 850 })
        await page.evaluate(async () => { await document.fonts.ready; document.activeElement?.blur(); window.scrollTo(0, 0) })
        await capture('resident-profile')
        await page.setViewportSize({ width: 390, height: 960 })
        await page.getByRole('button', { name: 'Dark mode' }).click()
        await profileNavigation.evaluate(element => element.scrollIntoView({ block: 'nearest', inline: 'nearest' }))
        await page.evaluate(() => window.scrollTo(0, 0))
        await page.screenshot({ path: resolve(screenshotDirectory, 'resident-profile-mobile.png'), fullPage: true, animations: 'disabled' })
        await page.getByRole('button', { name: 'Dark mode' }).click()
        await page.setViewportSize({ width: 390, height: 844 })
      }
      await page.getByRole('button', { name: 'Export my data', exact: true }).click()
      assert.equal(await page.getByLabel('Request type', { exact: true }).inputValue(), 'Export')
      await profileNavigation.click()
      await community.waitFor()
      assert.equal(await community.getAttribute('aria-checked'), 'true')
      await mobileSection.getByText('Verified mobile ••• 5726', { exact: true }).waitFor()
      assert.equal(await smsAlerts.getAttribute('aria-checked'), 'true')
      await smsAlerts.click()
      await mobileSection.getByText('Statement SMS alerts turned off.', { exact: true }).waitFor()
      await mobileSection.getByRole('button', { name: 'Remove association mobile number' }).click()
      await mobileSection.getByText('No mobile number verified for this association.', { exact: true }).waitFor()
      await page.getByText('••• 4821', { exact: true }).waitFor()
      await community.click()
      await page.getByText('Community updates turned off.', { exact: true }).waitFor()
      await page.getByRole('button', { name: 'Correct my details', exact: true }).click()
      assert.equal(await page.getByLabel('Request type', { exact: true }).inputValue(), 'Correction')
      await page.getByLabel('Request details').fill('Please correct the name on my profile.')
      await page.getByRole('button', { name: 'Submit request', exact: true }).click()
      await page.getByText('Privacy request submitted.', { exact: true }).waitFor()
      await page.getByRole('region', { name: 'My privacy request history' }).getByText('Open', { exact: true }).waitFor()
    }
    if (role === 'Treasurer') {
      await navigation.getByRole('button', { name: 'Compliance calendar', exact: true }).click()
      await page.getByText('Board secretary · Regulatory', { exact: true }).waitFor()
      assert.equal(await page.getByRole('button', { name: 'Add deadline', exact: true }).count(), 0)
      assert.equal(await navigation.getByRole('button', { name: 'Disputes', exact: true }).isEnabled(), true)
      await navigation.getByRole('button', { name: 'Expenses', exact: true }).click()
      await page.getByRole('button', { name: 'Add expense' }).click()
      const expenseDialog = page.getByRole('dialog', { name: 'Add expense' })
      await expenseDialog.waitFor()
      for (const width of [390, 1260]) {
        await page.setViewportSize({ width, height: 844 })
        const box = await expenseDialog.boundingBox()
        assert.ok(box && box.x >= 0 && box.x + box.width <= width)
      }
      await page.setViewportSize({ width: 390, height: 844 })
      await expenseDialog.getByLabel('Category', { exact: true }).selectOption('Capital project')
      await expenseDialog.getByLabel('Fund', { exact: true }).selectOption('Reserve')
      await expenseDialog.getByLabel('Payee').fill('Synthetic Roofing')
      await expenseDialog.getByLabel('Amount (PHP)').fill('24500.50')
      await expenseDialog.getByLabel(/Receipt or invoice/).setInputFiles({ name: 'receipt.png', mimeType: 'image/png', buffer: depositProof })
      await expenseDialog.getByRole('button', { name: 'Save expense' }).click()
      await page.getByRole('row', { name: /Synthetic Roofing.*Needs board approval/ }).waitFor()
      await navigation.getByRole('button', { name: 'Budget vs actual', exact: true }).click()
      await page.getByRole('button', { name: 'Propose budget', exact: true }).click()
      const budgetDialog = page.getByRole('dialog', { name: 'Propose annual budget' })
      await budgetDialog.waitFor()
      for (const width of [390, 1260]) {
        await page.setViewportSize({ width, height: 844 })
        const box = await budgetDialog.boundingBox()
        assert.ok(box && box.x >= 0 && box.x + box.width <= width)
      }
      await page.setViewportSize({ width: 390, height: 844 })
      await budgetDialog.getByRole('group', { name: 'Reserve', exact: true }).getByLabel('Capital project').fill('30000')
      await budgetDialog.getByRole('button', { name: 'Send to board' }).click()
      await page.getByRole('heading', { name: 'Pending budget proposal', exact: true }).waitFor()
      await page.getByText('No approved budget for 2026.', { exact: true }).waitFor()
      await navigation.getByRole('button', { name: 'Dashboard', exact: true }).click()
      await page.getByRole('button', { name: 'Record a payment', exact: true }).click()
      await page.getByRole('heading', { name: 'Collections', exact: true }).waitFor()
      await page.getByRole('button', { name: 'Offer payment plan', exact: true }).waitFor()
      await navigation.getByRole('button', { name: 'Payment plans', exact: true }).click()
      await page.getByRole('button', { name: 'Create a plan', exact: true }).click()
      const offer = page.getByRole('dialog', { name: 'Create a payment plan' })
      await offer.getByLabel('Unit', { exact: true }).selectOption(invitation)
      await offer.getByLabel('Number of months').selectOption('3')
      await offer.getByRole('button', { name: 'Review terms' }).click()
      await offer.getByText('₱33.01', { exact: true }).waitFor()
      assert.equal(await offer.getByText('₱33.00', { exact: true }).count(), 2)
      for (const width of [390, 1260]) {
        await page.setViewportSize({ width, height: 844 })
        const box = await offer.boundingBox()
        assert.ok(box && box.x >= 0 && box.x + box.width <= width)
      }
      await page.setViewportSize({ width: 390, height: 844 })
      await offer.getByRole('button', { name: 'Send offer to owner' }).click()
      await page.getByRole('row', { name: /A-12.*Awaiting owner acceptance/ }).waitFor()
      await navigation.getByRole('button', { name: 'Billing', exact: true }).click()
      await page.getByRole('button', { name: 'Review monthly penalties', exact: true }).click()
      await page.getByRole('region', { name: 'Penalty assessment entries' }).getByRole('row', { name: /A-12.*₱10.00.*₱0.50/ }).waitFor()
      await page.getByRole('button', { name: 'Post reviewed penalties', exact: true }).click()
      await page.getByText(/Penalties posted on 2026-11-25.*₱0.50/).waitFor()
      await page.getByRole('button', { name: 'Review monthly run', exact: true }).click()
      await page.getByText('Charges due 2026-11-25', { exact: true }).waitFor()
      await page.getByRole('button', { name: 'Post reviewed dues', exact: true }).click()
      await page.getByText('Monthly dues posted.', { exact: true }).waitFor()
      await page.getByText('Run posted for 2026-11-25', { exact: true }).waitFor()
      await page.getByRole('button', { name: 'Deliver statements', exact: true }).click()
      await page.getByText('1 delivered · 0 already delivered · 0 awaiting an eligible recipient', { exact: true }).waitFor()
      await page.getByRole('button', { name: 'Email delivered statements', exact: true }).click()
      await page.getByText(/1 submitted to relay.*0 awaiting verified email/).waitFor()
      await page.getByRole('button', { name: 'Text delivered statements', exact: true }).click()
      await page.getByText(/SMS · 4 submitted to gateway.*1 ready for the next batch/).waitFor()
      await page.getByRole('button', { name: 'Text next batch', exact: true }).click()
      const smsReceipt = page.getByText(/SMS · 0 submitted to gateway.*1 unconfirmed.*4 previously attempted/)
      await smsReceipt.waitFor()
      if (screenshotDirectory) {
        await page.setViewportSize({ width: 1330, height: 900 })
        await smsReceipt.scrollIntoViewIfNeeded()
        await capture('statement-sms-billing')
        await page.setViewportSize({ width: 390, height: 844 })
      }
      await page.getByRole('button', { name: 'Review monthly run', exact: true }).click()
      await page.getByText('Run posted for 2026-11-25', { exact: true }).waitFor()
      assert.equal(await page.getByRole('button', { name: 'Post reviewed dues', exact: true }).count(), 0)
      await navigation.getByRole('button', { name: 'Opening balances', exact: true }).click()
      await page.getByRole('button', { name: 'Review A-12', exact: true }).click()
      await page.getByRole('button', { name: 'Sign off and post', exact: true }).click()
      await page.getByText('Opening balance posted.', { exact: true }).waitFor()
      await page.getByLabel('Awaiting sign-off only').uncheck()
      await page.getByText(/Posted · Workbook row 2/).waitFor()
      await navigation.getByRole('button', { name: 'Statement', exact: true }).click()
      await page.getByRole('button', { name: 'Reverse unit dues due 2026-11-25' }).click()
      await page.getByLabel('Reason for reversal').fill('Duplicate charge')
      await page.getByRole('button', { name: 'Post reversal' }).click()
      await page.getByText('Reversal posted effective 2026-11-25.', { exact: true }).waitFor()
      await page.getByText('Reversals', { exact: true }).waitFor()
      const moreCharges = page.getByRole('button', { name: 'Load more charges', exact: true })
      await moreCharges.click()
      await page.getByText('Dues · P-01', { exact: true }).waitFor()
      await moreCharges.click()
      await page.getByRole('row', { name: /Reversal · Unit dues/ }).waitFor()
      await moreCharges.click()
      await page.getByRole('button', { name: 'Correct penalty for unit dues assessed 2026-11-25' }).click()
      const penaltyDialog = page.getByRole('dialog', { name: 'Correct this penalty' })
      await penaltyDialog.getByLabel('Reason for correction').fill('Duplicate assessment')
      await penaltyDialog.getByRole('button', { name: 'Post penalty credit' }).click()
      await page.getByText('Penalty credit posted effective 2026-11-25.', { exact: true }).waitFor()
      await page.getByText('Penalty credits', { exact: true }).waitFor()
      await navigation.getByRole('button', { name: 'Collections', exact: true }).click()
      await page.getByRole('heading', { name: 'Collections', exact: true }).waitFor()
      await page.getByRole('button', { name: 'Record cash or check', exact: true }).click()
      const dialog = page.getByRole('dialog', { name: 'Record cash or check payment' })
      await dialog.waitFor()
      for (const viewport of [{ width: 390, height: 844 }, { width: 1260, height: 760 }]) {
        await page.setViewportSize(viewport)
        const box = await dialog.boundingBox()
        assert.ok(box && box.x >= 0 && box.x + box.width <= viewport.width)
      }
      await page.setViewportSize({ width: 390, height: 844 })
      await dialog.getByLabel('Amount (PHP)').fill('1.25')
      await dialog.getByLabel('Method').selectOption('Check')
      await dialog.getByLabel('Association BIR invoice number (optional)').fill('000124')
      await dialog.getByRole('button', { name: 'Post payment', exact: true }).click()
      await page.getByText('Payment posted for 2026-11-25.', { exact: true }).waitFor()
      await page.getByText('Payments', { exact: true }).waitFor()
      for (const entry of [/Dues · P-01/, /Reversal · Unit dues/, /Payment · Check/]) {
        await moreCharges.click()
        await page.getByRole('row', { name: entry }).waitFor()
      }
      await page.getByText('Invoice 000124', { exact: true }).waitFor()
      await page.getByRole('button', { name: 'Reverse check payment on 2026-11-25' }).click()
      const reverseDialog = page.getByRole('dialog', { name: 'Reverse this payment' })
      await reverseDialog.getByLabel('Reason for reversal').fill('Check returned')
      await reverseDialog.getByRole('button', { name: 'Reverse payment', exact: true }).click()
      await page.getByText('Payment reversal posted effective 2026-11-25.', { exact: true }).waitFor()
      await page.getByText('Payment reversals', { exact: true }).waitFor()
      for (const entry of [/Dues · P-01/, /Reversal · Unit dues/, /Payment · Check/, /Payment reversal · Check/]) {
        await moreCharges.click()
        await page.getByRole('row', { name: entry }).waitFor()
      }
      await page.getByRole('row', { name: /Payment · Check.*Reversed/ }).waitFor()
      await page.getByRole('button', { name: 'View proof for BANK-01', exact: true }).click()
      const proofDialog = page.getByRole('dialog', { name: 'Deposit proof' })
      await proofDialog.getByRole('button', { name: 'Verify and post', exact: true }).click()
      await page.getByText('Deposit verified and posted to the unit statement.', { exact: true }).waitFor()
      await page.getByText('No deposits awaiting review.', { exact: true }).waitFor()
      await page.getByLabel('Pending only').uncheck()
      await page.getByRole('button', { name: 'Send decision email for BANK-01' }).click()
      await page.getByText('Decision email submitted to the mail relay.', { exact: true }).waitFor()
      await page.getByRole('button', { name: 'Reconcile', exact: true }).click()
      const matchDialog = page.getByRole('dialog', { name: 'Reconcile deposit' })
      await matchDialog.getByLabel('Bank statement date').fill('2026-11-25')
      await matchDialog.getByLabel('Bank statement reference').fill('LINE-01')
      await matchDialog.getByLabel('Bank statement amount (PHP)').fill('7.25')
      await matchDialog.getByRole('button', { name: 'Reconcile deposit', exact: true }).click()
      await page.getByRole('row', { name: /BANK-01.*Reconciled.*LINE-01/ }).waitFor()
      await page.getByRole('button', { name: 'Correct', exact: true }).click()
      const correctionDialog = page.getByRole('dialog', { name: 'Correct verified deposit' })
      await correctionDialog.getByLabel('Reason for correction').fill('Credited to the wrong unit')
      await correctionDialog.getByRole('button', { name: 'Correct verified deposit', exact: true }).click()
      await page.getByRole('row', { name: /BANK-01.*Corrected.*LINE-01/ }).waitFor()
    }
    await page.getByRole('button', { name: 'Back to association tools' }).click()
  }
  otherRole = 'BoardMember'
  await page.getByRole('button', { name: 'Open workspace' }).click()
  await navigation.getByRole('button', { name: 'Approvals', exact: true }).click()
  const expenseQueue = page.getByRole('region', { name: 'Expenses above the limit' })
  await expenseQueue.getByRole('link', { name: 'Download evidence for Synthetic Roofing' }).waitFor()
  await expenseQueue.getByRole('button', { name: 'Approve as board' }).click()
  await page.getByRole('dialog', { name: 'Approve expense' }).getByRole('button', { name: 'Record decision' }).click()
  await expenseQueue.getByText('No expenses awaiting board approval.', { exact: true }).waitFor()
  await navigation.getByRole('button', { name: 'Expenses', exact: true }).click()
  await page.getByRole('row', { name: /Synthetic Roofing.*Approved/ }).waitFor()
  await navigation.getByRole('button', { name: 'Budget vs actual', exact: true }).click()
  await page.getByRole('button', { name: 'Approve budget', exact: true }).click()
  const approveBudget = page.getByRole('dialog', { name: 'Approve annual budget' })
  await approveBudget.getByLabel(/Board resolution/).setInputFiles({
    name: 'resolution.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4\n%%EOF\n'),
  })
  await approveBudget.getByRole('button', { name: 'Record decision' }).click()
  await page.getByRole('link', { name: 'Download board resolution' }).waitFor()
  await page.getByLabel('Fund', { exact: true }).selectOption('Reserve')
  await page.getByRole('row', { name: /Capital project.*₱30,000.00.*₱24,500.50.*82%.*₱5,499.50/ }).waitFor()
  await page.getByLabel('Fund', { exact: true }).selectOption('Operating')
  await page.getByRole('row', { name: /Capital project.*₱0.00.*₱0.00/ }).waitFor()
  await navigation.getByRole('button', { name: 'Disputes', exact: true }).click()
  await page.getByText('Please check the parking rate.', { exact: true }).waitFor()
  await page.getByRole('button', { name: 'Uphold charge', exact: true }).click()
  const decision = page.getByRole('dialog', { name: 'Uphold charge' })
  await decision.waitFor()
  async function checkDecisionWidth(width) {
    await page.setViewportSize({ width, height: 844 })
    const box = await decision.boundingBox()
    assert.ok(box && box.x >= 0 && box.x + box.width <= width)
  }
  await checkDecisionWidth(390)
  await page.keyboard.press('Escape')
  await page.getByRole('button', { name: 'Dark mode' }).click()
  await page.getByRole('button', { name: 'Uphold charge', exact: true }).click()
  await checkDecisionWidth(1260)
  await decision.getByLabel('Decision reason').fill('The published rate applies.')
  await decision.getByRole('button', { name: 'Record decision' }).click()
  await page.getByText('No open disputes.', { exact: true }).waitFor()
  await page.getByLabel('Open disputes only').uncheck()
  await page.getByText('Unit A-12 · Upheld', { exact: true }).waitFor()
  await page.getByRole('button', { name: 'Back to association tools' }).click()
  otherRole = 'AssociationAdmin'
  await page.getByRole('button', { name: 'Open workspace' }).click()
  await navigation.getByRole('button', { name: 'Privacy requests', exact: true }).click()
  const privacyQueue = page.getByRole('region', { name: 'Privacy review queue' })
  await privacyQueue.getByRole('button', { name: 'Review Correct my data', exact: true }).click()
  await privacyQueue.getByLabel('Response to requester').fill('Your profile name has been corrected.')
  await privacyQueue.getByRole('button', { name: 'Post response and close', exact: true }).click()
  await privacyQueue.getByText('No open privacy requests.', { exact: true }).waitFor()
  await page.getByLabel('Show closed requests', { exact: true }).check()
  await privacyQueue.getByText('Your profile name has been corrected.', { exact: true }).waitFor()
  await page.getByRole('button', { name: 'Back to association tools' }).click()
  otherRole = 'Owner'
  await page.getByRole('button', { name: 'Open workspace' }).click()
  await navigation.getByRole('button', { name: 'Statement', exact: true }).click()
  await page.getByRole('button', { name: 'Load more charges', exact: true }).click()
  await page.getByRole('row', { name: /Dues · P-01.*Charge upheld.*The published rate applies/ }).waitFor()
  await navigation.getByRole('button', { name: 'Privacy requests', exact: true }).click()
  const privacyHistory = page.getByRole('region', { name: 'My privacy request history' })
  await privacyHistory.getByText('Your profile name has been corrected.', { exact: true }).waitFor()
  await privacyHistory.getByText('Resolved', { exact: true }).waitFor()
  if (screenshotDirectory) {
    await page.setViewportSize({ width: 1330, height: 820 })
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('privacy-request-history')
    await page.setViewportSize({ width: 390, height: 844 })
  }
  await page.getByRole('button', { name: 'New privacy request', exact: true }).click()
  await page.getByLabel('Request type').selectOption('Export')
  await page.getByLabel('Request details').fill('Please send a copy of the data linked to my account.')
  await page.getByLabel('Email my verified association address when this request closes').check()
  await page.getByRole('button', { name: 'Submit request', exact: true }).click()
  await privacyHistory.getByRole('heading', { name: 'Request a data export' }).waitFor()
  assert.equal(await privacyHistory.getByRole('button', { name: 'Download data export (JSON)' }).count(), 0)
  await page.getByRole('button', { name: 'Back to association tools' }).click()
  otherRole = 'AssociationAdmin'
  await page.getByRole('button', { name: 'Open workspace' }).click()
  await navigation.getByRole('button', { name: 'Privacy requests', exact: true }).click()
  await privacyQueue.getByRole('button', { name: 'Review Request a data export', exact: true }).click()
  await privacyQueue.getByLabel('Enable a seven-day data export for the requester').check()
  await privacyQueue.getByLabel('Response to requester').fill('Your data export is available in your request history.')
  await privacyQueue.getByRole('button', { name: 'Post response and close', exact: true }).click()
  await privacyQueue.getByText('No open privacy requests.', { exact: true }).waitFor()
  await page.getByLabel('Show closed requests', { exact: true }).check()
  await privacyQueue.getByText('Your data export is available in your request history.', { exact: true }).waitFor()
  await privacyQueue.getByText('Email update pending.', { exact: true }).waitFor()
  assert.equal(await privacyQueue.getByRole('button', { name: 'Download data export (JSON)' }).count(), 0)
  await page.getByRole('button', { name: 'Back to association tools' }).click()
  otherRole = 'Owner'
  await page.getByRole('button', { name: 'Open workspace' }).click()
  await navigation.getByRole('button', { name: 'Privacy requests', exact: true }).click()
  await page.getByText('Privacy email', { exact: true }).click()
  await page.getByLabel('Privacy email address', { exact: true }).fill('privacy@example.test')
  await page.getByRole('button', { name: 'Send verification code', exact: true }).click()
  await page.getByLabel('Email verification code', { exact: true }).fill('A'.repeat(32))
  await page.getByRole('button', { name: 'Verify privacy email', exact: true }).click()
  await page.getByText('An email is verified for this association.', { exact: true }).waitFor()
  const [exportFile] = await Promise.all([page.waitForEvent('download'),
    privacyHistory.getByRole('button', { name: 'Download data export (JSON)' }).click()])
  assert.equal(exportFile.suggestedFilename(), 'komunidad-personal-data.json')
  if (screenshotDirectory) {
    await page.setViewportSize({ width: 1330, height: 980 })
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('privacy-data-export')
  }
  await page.getByRole('button', { name: 'Back to association tools' }).click()
  otherRole = 'AssociationAdmin'
  await page.getByRole('button', { name: 'Open workspace' }).click()
  await navigation.getByRole('button', { name: 'Privacy requests', exact: true }).click()
  await page.getByLabel('Show closed requests', { exact: true }).check()
  await privacyQueue.getByRole('button', { name: 'Send email update', exact: true }).click()
  await privacyQueue.getByText('Email submitted to the mail relay.', { exact: true }).waitFor()
  if (screenshotDirectory) {
    await page.setViewportSize({ width: 1330, height: 980 })
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('privacy-email-notifications')
  }
  await page.getByRole('button', { name: 'Back to association tools' }).click()
  const annualDialog = page.getByRole('dialog', { name: 'Annual financial activity', exact: true })
  const reconciliation = annualDialog.getByRole('region', { name: 'Annual statement reconciliation' })
  async function openClosedYear(role) {
    otherRole = role
    await page.getByRole('button', { name: 'Open workspace' }).click()
    await navigation.getByRole('button', { name: 'Reports', exact: true }).click()
    await page.getByRole('button', { name: 'View annual activity', exact: true }).click()
    await annualDialog.getByText('Activity through 2026-11-25').waitFor()
    assert.equal(await reconciliation.count(), 0)
    await annualDialog.getByLabel('Calendar year').fill('2025')
    await annualDialog.getByRole('button', { name: 'View year' }).click()
    await reconciliation.getByText('Association net collections', { exact: true }).waitFor()
  }
  await openClosedYear('Treasurer')
  await reconciliation.getByRole('button', { name: 'Prepare reconciliation' }).click()
  for (const [fund, amounts] of [['Operating', ['500', '100', '-5', '540']], ['Reserve', ['50', '25', '5', '80']]]) {
    const group = reconciliation.getByRole('group', { name: fund + ' fund' })
    for (const [index, label] of ['Opening balance', 'Allocated net collections', 'Other movement', 'Verified closing balance'].entries()) {
      await group.getByLabel(label + ' (PHP)', { exact: true }).fill(amounts[index])
    }
    await group.getByLabel('Supporting records reference').fill(fund + ' statement')
    await group.getByLabel('Other movement explanation').fill('Reallocation between funds')
  }
  await reconciliation.getByRole('button', { name: 'Submit for sign-off' }).click()
  await reconciliation.getByText('Reconciliation submitted for board review.').waitFor()
  await annualDialog.getByRole('button', { name: 'Close', exact: true }).click()
  await page.getByRole('button', { name: 'Back to association tools' }).click()
  await openClosedYear('BoardMember')
  await reconciliation.getByRole('button', { name: 'Sign reconciliation', exact: true }).click()
  await reconciliation.getByLabel('Board resolution reference').fill('Board resolution 2026-01')
  await reconciliation.getByRole('button', { name: 'Record sign-off' }).click()
  await reconciliation.getByText('Board sign-off recorded.').waitFor()
  const [signedReconciliation] = await Promise.all([page.waitForEvent('download'),
    reconciliation.getByRole('button', { name: 'Download signed reconciliation CSV' }).click()])
  assert.equal(signedReconciliation.suggestedFilename(), 'annual-reconciliation-2025.csv')
  if (screenshotDirectory) {
    await page.setViewportSize({ width: 1330, height: 1100 })
    await reconciliation.getByRole('heading', { name: 'Annual statement reconciliation' }).evaluate(node => node.scrollIntoView())
    await capture('annual-reconciliation')
  }
  await reconciliation.getByRole('button', { name: 'Annual statement package', exact: true }).click()
  const packagePanel = annualDialog.getByRole('region', { name: 'Annual statement package', exact: true })
  await packagePanel.getByText('No statement packages for this reconciliation.').waitFor()
  assert.equal(await packagePanel.getByRole('button', { name: 'Prepare statement package' }).count(), 0)
  await annualDialog.getByRole('button', { name: 'Close', exact: true }).click()
  await page.getByRole('button', { name: 'Back to association tools' }).click()
  await openClosedYear('Treasurer')
  await reconciliation.getByRole('button', { name: 'Annual statement package', exact: true }).click()
  await packagePanel.getByRole('button', { name: 'Prepare statement package' }).click()
  await packagePanel.getByLabel('Verified financial statement PDF').setInputFiles({ name: 'statement.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4\nStatement\n%%EOF') })
  await packagePanel.getByLabel('Separate certification and attestation PDF').setInputFiles({ name: 'certification.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4\nCertification\n%%EOF') })
  await packagePanel.getByRole('button', { name: 'Save statement package' }).click()
  await packagePanel.getByText('Annual statement package saved.').waitFor()
  if (screenshotDirectory) {
    await packagePanel.getByRole('button', { name: 'Download package ZIP' }).scrollIntoViewIfNeeded()
    await capture('annual-statement-package')
  }
  const [statementPackage] = await Promise.all([page.waitForEvent('download'),
    packagePanel.getByRole('button', { name: 'Download package ZIP' }).click()])
  assert.equal(statementPackage.suggestedFilename(), 'annual-statement-2025.zip')
  await annualDialog.getByRole('button', { name: 'Close', exact: true }).click()
  await page.getByRole('button', { name: 'Back to association tools' }).click()
  otherRole = 'Owner'
  await page.getByRole('button', { name: 'Open workspace' }).click()
  await navigation.getByRole('button', { name: 'Visitors', exact: true }).click()
  await page.getByRole('button', { name: 'New visitor pass', exact: true }).click()
  const visitDate = new Date(Date.now() + 32 * 3600000).toISOString().slice(0, 10)
  await page.getByLabel('Visitor name', { exact: true }).fill('Synthetic Guest')
  await page.getByLabel('Visit date (PH)', { exact: true }).fill(visitDate)
  await page.getByLabel('From (PH)', { exact: true }).fill('09:00')
  await page.getByLabel('Until (PH)', { exact: true }).fill('13:30')
  await page.getByRole('button', { name: 'Create pass', exact: true }).click()
  const qr = page.getByRole('img', { name: 'Visitor pass QR code', exact: true })
  await qr.waitFor()
  const visitorHistory = page.getByRole('region', { name: 'My visitor pass history', exact: true })
  await visitorHistory.getByText('048152', { exact: true }).waitFor()
  const visitorLink = await page.getByLabel('Pass link', { exact: true }).inputValue()
  assert.equal(visitorLink, origin + '/p/#pass=' + visitorToken)
  const pixels = await qr.evaluate(canvas => ({ width: canvas.width, height: canvas.height,
    pixels: Array.from(canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height).data) }))
  assert.equal(jsQR(new Uint8ClampedArray(pixels.pixels), pixels.width, pixels.height)?.data, visitorLink)
  const [qrDownload] = await Promise.all([page.waitForEvent('download'),
    page.getByRole('button', { name: 'Download QR code', exact: true }).click()])
  assert.equal(qrDownload.suggestedFilename(), 'komunidad-visitor-pass.png')
  if (screenshotDirectory) {
    await page.setViewportSize({ width: 1330, height: 950 })
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('visitor-passes')
    await qrDownload.saveAs(resolve(screenshotDirectory, 'visitor-pass-qr.png'))
  }
  const anonymous = await browser.newPage({ viewport: { width: 390, height: 844 } })
  const publicErrors = []
  anonymous.on('pageerror', error => publicErrors.push(error.message))
  anonymous.on('console', message => { if (message.type() === 'error') publicErrors.push(message.text()) })
  const publicPass = await anonymous.goto(visitorLink)
  assert.equal(publicPass.status(), 200)
  assert.match(publicPass.headers()['cache-control'], /no-store/)
  await anonymous.getByRole('img', { name: 'Visitor pass QR code', exact: true }).waitFor({ timeout: 5000 }).catch(async error => {
    throw new Error(`Public visitor pass failed to render: ${await anonymous.locator('body').innerText()} ${publicErrors.join(' | ')}`, { cause: error })
  })
  assert.equal(await anonymous.getByText('Synthetic Guest', { exact: true }).count(), 0)
  assert.equal(await anonymous.getByText('048152', { exact: true }).count(), 0)
  await anonymous.close()
  await visitorHistory.getByRole('button', { name: 'Revoke pass for Synthetic Guest', exact: true }).click()
  await visitorHistory.getByRole('button', { name: 'Confirm revocation', exact: true }).click()
  await visitorHistory.getByText('Revoked', { exact: true }).waitFor()
  assert.equal(await qr.count(), 0)
  assert.equal(await visitorHistory.getByText('048152', { exact: true }).count(), 0)
  await page.getByRole('button', { name: 'Back to association tools' }).click()
  otherRole = 'Guard'
  await page.getByRole('button', { name: 'Open workspace' }).click()
  await page.getByRole('heading', { name: 'Main gate', exact: true }).waitFor()
  const gateLog = page.getByRole('region', { name: "Today's entries", exact: true })
  await gateLog.getByText('No entries yet.', { exact: true }).waitFor()
  await page.getByLabel('Pass code', { exact: true }).fill('319551')
  await page.getByRole('button', { name: 'Check code', exact: true }).click()
  await page.getByRole('heading', { name: 'Valid pass', exact: true }).waitFor()
  await page.getByRole('button', { name: 'Scan QR', exact: true }).click()
  await page.getByLabel('Choose QR image', { exact: true }).setInputFiles({ name: 'visitor-pass.png', mimeType: 'image/png',
    buffer: await QRCode.toBuffer(origin + '/p/#pass=' + currentGateToken) })
  await page.getByRole('heading', { name: 'Valid pass', exact: true }).waitFor()
  const cameraQr = QRCode.create(origin + '/p/#pass=' + currentGateToken).modules
  await page.evaluate(({ modules, size }) => {
    navigator.mediaDevices.getUserMedia = async () => {
      const canvas = document.createElement('canvas')
      const scale = 6
      const padding = 4
      canvas.width = canvas.height = (size + padding * 2) * scale
      const context = canvas.getContext('2d')
      const feed = canvas.captureStream(15)
      function draw() {
        context.fillStyle = '#fff'
        context.fillRect(0, 0, canvas.width, canvas.height)
        context.fillStyle = '#000'
        for (let row = 0; row < size; row++) {
          for (let column = 0; column < size; column++) {
            if (modules[row * size + column]) context.fillRect((column + padding) * scale, (row + padding) * scale, scale, scale)
          }
        }
      }
      const frames = setInterval(draw, 80)
      const track = feed.getVideoTracks()[0]
      const stop = track.stop.bind(track)
      track.stop = () => { clearInterval(frames); stop(); window.gateTestCameraStopped = true }
      draw()
      return feed
    }
  }, { modules: Array.from(cameraQr.data), size: cameraQr.size })
  await page.getByRole('button', { name: 'Scan QR', exact: true }).click()
  await page.getByRole('button', { name: 'Use camera', exact: true }).click()
  await page.getByRole('heading', { name: 'Valid pass', exact: true }).waitFor()
  assert.equal(await page.evaluate(() => window.gateTestCameraStopped), true)
  if (screenshotDirectory) {
    await page.setViewportSize({ width: 390, height: 950 })
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('guard-pass-check')
  }
  await page.getByRole('button', { name: 'Log entry', exact: true }).click()
  await gateLog.getByText('Synthetic Gate Guest', { exact: true }).waitFor()
  if (screenshotDirectory) {
    await page.setViewportSize({ width: 1330, height: 900 })
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('guard-gate-entries')
  }
  await page.getByLabel('Pass code', { exact: true }).fill('319551')
  await page.getByRole('button', { name: 'Check code', exact: true }).click()
  await page.getByText('This pass is unavailable for entry. Check the code and visit window with the visitor.', { exact: true }).waitFor()
  gateDate = '2026-11-29'
  await page.getByRole('button', { name: 'Refresh entries', exact: true }).click()
  await gateLog.getByText('No entries yet.', { exact: true }).waitFor()
  await page.getByRole('button', { name: 'Visitors inside', exact: true }).click()
  const insideVisitors = page.getByRole('region', { name: 'Visitors inside', exact: true })
  await insideVisitors.getByText('Synthetic Gate Guest', { exact: true }).waitFor()
  await insideVisitors.getByRole('button', { name: 'Log exit for Synthetic Gate Guest', exact: true }).click()
  await insideVisitors.getByRole('button', { name: 'Confirm exit', exact: true }).click()
  await insideVisitors.getByText('No visitors inside.', { exact: true }).waitFor()
  await page.getByRole('button', { name: "Today's exits", exact: true }).click()
  const exitLog = page.getByRole('region', { name: "Today's exits", exact: true })
  await exitLog.getByText('Synthetic Gate Guest', { exact: true }).waitFor()
  await exitLog.getByText(/Exited Nov 29, 2026, 8:05 AM PH/).waitFor()
  assert.equal(await exitLog.getByRole('button', { name: /Log exit/ }).count(), 0)
  if (screenshotDirectory) {
    await page.setViewportSize({ width: 1330, height: 900 })
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('guard-gate-exits')
  }

  await page.setViewportSize({ width: 390, height: 1080 })
  otherRole = 'Owner'
  await page.getByRole('button', { name: 'Back to association tools' }).click()
  await page.getByRole('button', { name: 'Open workspace' }).click()
  await navigation.getByRole('button', { name: 'Requests', exact: true }).click()
  await page.getByText('No maintenance requests to show.').waitFor()
  await page.getByRole('button', { name: 'New request', exact: true }).click()
  await page.getByLabel('What needs fixing?').fill('Streetlight out near the entrance')
  await page.getByLabel('Category').selectOption('Streetlights')
  await page.getByLabel('Details (optional)').fill('The light beside the pedestrian gate is out.')
  await page.getByLabel('Photo (optional, JPEG or PNG up to 2 MB)').setInputFiles({
    name: 'light.png', mimeType: 'image/png', buffer: maintenancePhoto,
  })
  if (screenshotDirectory) {
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('maintenance-resident-request')
  }
  await page.getByRole('button', { name: 'Send request', exact: true }).click()
  await page.getByText('Request sent to the association office.').waitFor()
  await page.getByRole('region', { name: 'My requests', exact: true }).getByText('Streetlight out near the entrance').waitFor()

  otherRole = 'PropertyManager'
  await page.getByRole('button', { name: 'Back to association tools' }).click()
  await page.getByRole('button', { name: 'Open workspace' }).click()
  await page.setViewportSize({ width: 1330, height: 960 })
  await navigation.getByRole('button', { name: 'Maintenance', exact: true }).click()
  const maintenanceTable = page.getByRole('region', { name: 'Maintenance queue', exact: true })
  await maintenanceTable.getByRole('button', { name: 'Streetlight out near the entrance' }).click()
  const maintenanceDetails = page.getByRole('region', { name: 'Request details', exact: true })
  const photoReady = page.waitForEvent('download')
  await maintenanceDetails.getByRole('button', { name: 'Download photo' }).click()
  assert.equal((await photoReady).suggestedFilename(), 'maintenance-photo.png')
  await maintenanceDetails.getByLabel('Assigned to').selectOption('staff:' + successorUserId)
  await maintenanceDetails.getByLabel('Status').selectOption('InProgress')
  await maintenanceDetails.getByRole('button', { name: 'Save changes' }).click()
  await maintenanceTable.getByRole('cell', { name: 'In progress' }).waitFor()
  if (screenshotDirectory) {
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('maintenance-officer-queue')
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await capture('maintenance-officer-queue-dark')
    await page.getByRole('button', { name: 'Dark mode' }).click()
  }
  await navigation.getByRole('button', { name: 'Vendors', exact: true }).click()
  const readyCard = page.getByRole('region', { name: 'Synthetic Electric Works', exact: true })
  const blockedCard = page.getByRole('region', { name: 'Synthetic Plumbing', exact: true })
  await readyCard.getByText('Eligible', { exact: true }).waitFor()
  await readyCard.getByText('No expiry', { exact: true }).waitFor()
  await blockedCard.getByText('Cannot be assigned', { exact: true }).waitFor()
  await blockedCard.getByText('Expired Oct 15, 2026', { exact: true }).waitFor()
  if (screenshotDirectory) {
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('vetted-vendors')
    await page.setViewportSize({ width: 390, height: 1080 })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('vetted-vendors-mobile-dark')
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.setViewportSize({ width: 1330, height: 960 })
  }
  await readyCard.getByRole('button', { name: 'Edit vendor' }).click()
  await page.getByLabel('Rating out of 5 (optional)').fill('4.7')
  await page.getByRole('button', { name: 'Save vendor' }).click()
  await readyCard.getByText(/Rating 4\.7/).waitFor()

  await navigation.getByRole('button', { name: 'Maintenance', exact: true }).click()
  await maintenanceTable.getByRole('button', { name: 'Streetlight out near the entrance' }).click()
  assert.equal(await maintenanceDetails.locator('option[value="vendor:' + blockedVendorId + '"]').count(), 0)
  await maintenanceDetails.getByLabel('Assigned to').selectOption('vendor:' + eligibleVendorId)
  await maintenanceDetails.getByLabel('Status').selectOption('Resolved')
  await maintenanceDetails.getByRole('button', { name: 'Save changes' }).click()
  await maintenanceTable.getByText('No open maintenance requests.').waitFor()
  await page.getByLabel('Open requests only').uncheck()
  await maintenanceTable.getByRole('cell', { name: 'Resolved' }).waitFor()
  await maintenanceTable.getByRole('cell', { name: 'Synthetic Electric Works' }).waitFor()
  otherRole = 'Treasurer'
  await page.getByRole('button', { name: 'Back to association tools' }).click()
  await page.getByRole('button', { name: 'Open workspace' }).click()
  await navigation.getByRole('button', { name: 'Vendors', exact: true }).click()
  await readyCard.getByText(/1 completed job/).waitFor()
  assert.equal(await page.getByRole('button', { name: 'Edit vendor' }).count(), 0)

  otherRole = 'PropertyManager'
  boundTenant = undefined
  await page.goto(origin + '/onboarding/')
  await page.getByRole('button', { name: 'Open property manager portfolio' }).click()
  await page.getByRole('heading', { name: 'Portfolio', exact: true }).waitFor()
  const portfolio = page.getByRole('region', { name: 'Managed associations', exact: true })
  await portfolio.getByText('Annual filing', { exact: true }).waitFor()
  await portfolio.getByText('Privacy acknowledgment required', { exact: true }).waitFor()
  await page.getByText('Summaries are available for 1 of 2 managed associations.', { exact: false }).waitFor()
  await portfolio.getByRole('button', { name: 'Open maintenance for Synthetic association' }).click()
  await page.getByRole('heading', { name: 'Maintenance requests', exact: true }).waitFor()

  await navigation.getByRole('button', { name: 'All associations', exact: true }).click()
  await portfolio.getByRole('button', { name: 'Review privacy notice for ' + condoName }).click()
  await page.getByLabel('I acknowledge the privacy notice.').check()
  await page.getByRole('button', { name: 'Acknowledge and continue' }).click()
  await page.getByRole('heading', { name: 'Association dashboard', exact: true }).waitFor()
  await page.locator('.office-association').getByText(condoName, { exact: true }).waitFor()
  assert.equal(condoAcknowledged, true)

  await navigation.getByRole('button', { name: 'All associations', exact: true }).click()
  await portfolio.getByRole('cell', { name: '420', exact: true }).waitFor()
  await page.getByText('89%', { exact: true }).waitFor()
  if (screenshotDirectory) {
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('property-manager-portfolio')
    await page.setViewportSize({ width: 390, height: 1150 })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.evaluate(() => window.scrollTo(0, 0))
    await page.screenshot({ path: resolve(screenshotDirectory, 'property-manager-portfolio-mobile-dark.png'),
      fullPage: true, animations: 'disabled' })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.setViewportSize({ width: 1330, height: 960 })
  }
  await portfolio.getByRole('button', { name: 'Open ' + condoName }).click()
  await page.getByRole('heading', { name: 'Association dashboard', exact: true }).waitFor()
  await navigation.getByRole('button', { name: 'All associations', exact: true }).click()
  await portfolio.getByRole('button', { name: 'Open Synthetic association', exact: true }).click()
  await page.locator('.office-association').getByText('Synthetic association', { exact: true }).waitFor()

  await navigation.getByRole('button', { name: 'All associations', exact: true }).click()
  await portfolio.getByRole('button', { name: 'Open ' + condoName }).waitFor()
  condoRevoked = true
  await portfolio.getByRole('button', { name: 'Open ' + condoName }).click()
  await page.getByRole('alert').filter({ hasText: 'This account does not have the required access to this association.' }).waitFor()
  await portfolio.getByRole('rowheader', { name: condoName }).waitFor({ state: 'hidden' })

  otherRole = 'DeveloperRepresentative'
  await page.goto(origin + '/onboarding/')
  await page.getByRole('button', { name: 'Open Developer workspace' }).click()
  await page.getByRole('heading', { name: 'All projects', exact: true }).waitFor()
  const projects = page.getByRole('region', { name: 'Projects', exact: true })
  await projects.getByRole('rowheader', { name: /Synthetic Greenfields/ }).waitFor()
  await page.getByRole('button', { name: 'Add project', exact: true }).click()
  const projectDialog = page.getByRole('dialog', { name: 'Add project', exact: true })
  await projectDialog.getByLabel('Project name', { exact: true }).fill('Synthetic Riverside')
  await projectDialog.getByLabel('Town', { exact: true }).fill('Mandaue')
  await projectDialog.getByLabel('Association template').selectOption('Condominium')
  await projectDialog.getByLabel('Planned units').fill('180')
  await projectDialog.getByLabel('Phases').fill('3')
  await projectDialog.getByLabel('Target turnover').fill('2029-03-31')
  await projectDialog.getByRole('button', { name: 'Create project' }).click()
  await projects.getByRole('button', { name: 'Review privacy notice for Synthetic Riverside' }).click()
  await page.getByLabel('I acknowledge the privacy notice.').check()
  await page.getByRole('button', { name: 'Acknowledge and continue' }).click()
  await page.getByRole('heading', { name: 'Synthetic Riverside', exact: true }).waitFor()
  await page.locator('[aria-current="step"]').filter({ hasText: 'Selling' }).waitFor()
  const projectOverviewUrl = page.url()
  const projectTeam = page.getByRole('region', { name: 'Team on this project' })
  await page.getByRole('region', { name: 'Turnover readiness' }).getByText('0% complete', { exact: true }).waitFor()
  await projectTeam.getByText('project-lead', { exact: true }).waitFor()
  await projectTeam.getByRole('button', { name: 'Manage access' }).waitFor()
  const selectedProjectMenu = navigation.locator('.office-nav-group').filter({
    has: page.getByRole('button', { name: 'Project overview', exact: true }),
  })
  const projectMenuLabels = ['Project overview', 'Turnover readiness', 'Unsold units', 'Handover package', 'Dashboard', 'Units and members']
  assert.deepEqual(await selectedProjectMenu.getByRole('button').allTextContents(), projectMenuLabels)
  const originalWidth = page.viewportSize()
  if (screenshotDirectory) {
    await page.setViewportSize({ width: 1330, height: 960 })
    await page.evaluate(async () => { await document.fonts.ready; document.activeElement?.blur(); window.scrollTo(0, 0) })
    await page.screenshot({ path: resolve(screenshotDirectory, 'developer-project-overview.png'), fullPage: true, animations: 'disabled' })
    await page.setViewportSize({ width: 390, height: 1000 })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.evaluate(() => window.scrollTo(0, 0))
    await page.screenshot({ path: resolve(screenshotDirectory, 'developer-project-overview-mobile.png'), fullPage: true, animations: 'disabled' })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.setViewportSize(originalWidth)
  }
  await selectedProjectMenu.getByRole('button', { name: 'Dashboard', exact: true }).click()
  await page.getByRole('heading', { name: 'Association dashboard', exact: true }).waitFor()
  assert.equal(new URL(page.url()).searchParams.get('view'), 'dashboard')
  await page.reload()
  await page.getByRole('heading', { name: 'Association dashboard', exact: true }).waitFor()
  await selectedProjectMenu.getByRole('button', { name: 'Units and members', exact: true }).click()
  await page.getByRole('rowheader', { name: 'R-101', exact: true }).waitFor()
  assert.equal(new URL(page.url()).searchParams.get('view'), 'units')
  await page.goto(projectOverviewUrl.replace('view=overview', 'view=expenses'))
  await page.getByRole('button', { name: 'Open Developer workspace' }).waitFor()
  await page.waitForURL(origin + '/onboarding/')
  projectFinance = true
  await page.goto(projectOverviewUrl)
  await projectTeam.getByText('project-lead', { exact: true }).waitFor()
  assert.deepEqual(await selectedProjectMenu.getByRole('button').allTextContents(), [...projectMenuLabels, 'Collections', 'Expenses', 'Reports'])
  for (const operation of ['Collections', 'Expenses', 'Reports']) {
    await selectedProjectMenu.getByRole('button', { name: operation, exact: true }).click()
    await page.getByRole('heading', { name: operation, exact: true }).waitFor()
    assert.equal(new URL(page.url()).searchParams.get('view'), operation.toLowerCase())
    assert.equal(new URL(page.url()).searchParams.get('project'), new URL(projectOverviewUrl).searchParams.get('project'))
  }
  projectFinance = false
  await page.goto(projectOverviewUrl)

  await page.getByRole('button', { name: 'Open checklist', exact: true }).click()
  const checklist = page.getByRole('region', { name: 'Turnover checklist' })
  await checklist.getByRole('button', { name: 'Update Records complete and reconciled' }).click()
  await checklist.getByLabel('Mark done').check()
  await checklist.getByLabel('Evidence reference').fill('Synthetic reconciliation packet 42')
  await checklist.getByRole('button', { name: 'Save item' }).click()
  await checklist.getByText('Synthetic reconciliation packet 42', { exact: false }).waitFor()
  const riversideUrl = page.url()
  const switcher = page.getByRole('combobox', { name: 'Switch project' })
  await switcher.selectOption({ label: 'Synthetic Greenfields' })
  await page.getByRole('main').getByRole('paragraph').filter({ hasText: /^Synthetic Greenfields$/ }).waitFor()
  await checklist.getByRole('heading', { name: 'Records complete and reconciled' }).waitFor()
  assert.equal(await checklist.getByText('Synthetic reconciliation packet 42', { exact: false }).count(), 0)
  await switcher.selectOption({ label: 'Synthetic Riverside' })
  await checklist.getByText('Synthetic reconciliation packet 42', { exact: false }).waitFor()
  assert.equal(page.url(), riversideUrl)
  await page.reload()
  await checklist.getByText('Synthetic reconciliation packet 42', { exact: false }).waitFor()
  if (screenshotDirectory) {
    await page.evaluate(async () => {
      await document.fonts.ready
      document.activeElement?.blur()
      window.scrollTo(0, 0)
    })
    await page.screenshot({ path: resolve(screenshotDirectory, 'developer-turnover-readiness.png'), fullPage: true, animations: 'disabled' })
    await page.setViewportSize({ width: 390, height: 1150 })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.screenshot({ path: resolve(screenshotDirectory, 'developer-turnover-readiness-mobile.png'), fullPage: true, animations: 'disabled' })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.setViewportSize({ width: 1330, height: 960 })
  }

  await page.getByRole('button', { name: 'Go to handover package', exact: true }).click()
  const handoverContents = page.getByRole('region', { name: 'Package contents' })
  await handoverContents.getByText('Registered units', { exact: true }).waitFor()
  await switcher.selectOption({ label: 'Synthetic Greenfields' })
  await page.getByRole('main').getByRole('paragraph').filter({ hasText: /^Synthetic Greenfields$/ }).waitFor()
  await switcher.selectOption({ label: 'Synthetic Riverside' })
  await handoverContents.getByText('Registered units', { exact: true }).waitFor()
  const handoverUrl = page.url()
  await page.reload()
  await handoverContents.getByText('Registered units', { exact: true }).waitFor()
  await page.getByText('Bank accounts and signatories transferred', { exact: true }).waitFor()
  assert.equal(await handoverContents.getByText('Restricted', { exact: true }).count(), 4)
  const downloadEvent = page.waitForEvent('download')
  await handoverContents.getByRole('button', { name: 'Export handover package' }).click()
  assert.equal((await downloadEvent).suggestedFilename(), 'handover-smoke.zip')
  await page.getByText('Handover package downloaded.', { exact: true }).waitFor()
  await handoverContents.getByRole('button', { name: 'Refresh preview' }).click()
  await handoverContents.getByRole('button', { name: 'Export handover package' }).waitFor()
  if (screenshotDirectory) {
    await page.evaluate(() => { document.activeElement?.blur(); window.scrollTo(0, 0) })
    await capture('developer-handover')
    await page.setViewportSize({ width: 390, height: 1150 })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.screenshot({ path: resolve(screenshotDirectory, 'developer-handover-mobile.png'), fullPage: true, animations: 'disabled' })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.setViewportSize({ width: 1330, height: 960 })
  }

  await navigation.getByRole('button', { name: 'Unsold units', exact: true }).click()
  const inventory = page.getByRole('region', { name: 'Project inventory' })
  await inventory.getByRole('button', { name: 'Classify R-102' }).click()
  await page.getByRole('button', { name: 'Save inventory' }).click()
  await inventory.getByRole('button', { name: 'Record sale for R-102' }).waitFor()
  assert.equal(await inventory.getByRole('button', { name: /^Record developer payment/ }).count(), 0)
  const inventoryUrl = page.url()
  await switcher.selectOption({ label: 'Synthetic Greenfields' })
  await inventory.getByText('No units found.', { exact: true }).waitFor()
  await switcher.selectOption({ label: 'Synthetic Riverside' })
  await inventory.getByRole('rowheader', { name: 'R-101' }).waitFor()
  if (screenshotDirectory) {
    await page.evaluate(() => { document.activeElement?.blur(); window.scrollTo(0, 0) })
    await capture('developer-unsold-units')
    await page.setViewportSize({ width: 390, height: 1150 })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.screenshot({ path: resolve(screenshotDirectory, 'developer-unsold-units-mobile.png'), fullPage: true, animations: 'disabled' })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.setViewportSize({ width: 1330, height: 960 })
  }

  await navigation.getByRole('button', { name: 'All projects', exact: true }).click()
  await page.getByRole('button', { name: 'Invite new buyers', exact: true }).click()
  const buyerDialog = page.getByRole('dialog', { name: 'Invite new buyers' })
  const buyerProject = buyerDialog.getByRole('combobox', { name: 'Project', exact: true })
  await buyerProject.selectOption({ label: 'Synthetic Greenfields' })
  await buyerDialog.getByText('No available sold units in this list.', { exact: true }).waitFor()
  await buyerProject.selectOption({ label: 'Synthetic Riverside' })
  await buyerDialog.getByRole('combobox', { name: 'Sold unit', exact: true }).selectOption({ label: 'R-204' })
  await buyerDialog.getByLabel('Buyer account username').fill('synthetic-buyer')
  if (screenshotDirectory) {
    await capture('developer-buyer-invite')
    await page.setViewportSize({ width: 390, height: 930 })
    await capture('developer-buyer-invite-mobile')
    await page.setViewportSize({ width: 1330, height: 960 })
  }
  await buyerDialog.getByRole('button', { name: 'Create buyer invitation' }).click()
  const privateBuyerLink = buyerDialog.getByLabel('Private invitation link')
  await privateBuyerLink.waitFor()
  assert.match(await privateBuyerLink.inputValue(), /#tenant=.*&invite=.*&token=c{64}$/)
  await buyerDialog.getByRole('button', { name: 'Cancel invitation for R-204' }).click()
  await buyerDialog.getByRole('button', { name: 'Confirm cancellation' }).click()
  await buyerDialog.getByText('Buyer invitation canceled.', { exact: true }).waitFor()
  await privateBuyerLink.waitFor({ state: 'hidden' })
  await buyerDialog.getByRole('combobox', { name: 'Sold unit', exact: true }).selectOption({ label: 'R-204' })
  await buyerDialog.getByLabel('Buyer account username').fill('synthetic-buyer')
  await buyerDialog.getByLabel('Buyer email (optional)').fill('buyer@example.test')
  await buyerDialog.getByRole('button', { name: 'Create buyer invitation' }).click()
  await buyerDialog.getByText('Invitation submitted by email.', { exact: true }).waitFor()
  assert.equal(await privateBuyerLink.count(), 0)
  await buyerDialog.getByRole('button', { name: 'Close', exact: true }).click()

  await navigation.getByRole('button', { name: 'Manage projects', exact: true }).click()
  await projects.getByRole('button', { name: 'Edit Synthetic Riverside' }).click()
  const editProject = page.getByRole('dialog', { name: 'Edit project', exact: true })
  await editProject.getByLabel('Planned units').fill('185')
  await editProject.getByLabel('Stage').selectOption('FirstMoveIns')
  await editProject.getByRole('button', { name: 'Save project' }).click()
  await projects.getByRole('cell', { name: '185', exact: true }).waitFor()
  if (screenshotDirectory) {
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('developer-manage-projects')
  }

  await navigation.getByRole('button', { name: 'All projects', exact: true }).click()
  await projects.getByRole('cell', { name: /185.*0 registered/ }).waitFor()
  if (screenshotDirectory) {
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('developer-all-projects')
    await page.setViewportSize({ width: 390, height: 1150 })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.evaluate(() => window.scrollTo(0, 0))
    await page.screenshot({ path: resolve(screenshotDirectory, 'developer-all-projects-mobile-dark.png'),
      fullPage: true, animations: 'disabled' })
    await page.getByRole('button', { name: 'Dark mode' }).click()
  }
  await projects.getByRole('button', { name: 'Open Synthetic Greenfields' }).click()
  await page.getByRole('heading', { name: 'Synthetic Greenfields', exact: true }).waitFor()
  await page.getByText('75%', { exact: true }).waitFor()

  await page.setViewportSize({ width: 1330, height: 960 })
  await navigation.getByRole('button', { name: 'Team and access', exact: true }).click()
  const matrix = page.getByRole('region', { name: 'Team assignment matrix' })
  await matrix.getByRole('rowheader', { name: /project-staff/ }).waitFor()
  await page.getByRole('button', { name: 'Invite team member', exact: true }).click()
  const teamDialog = page.getByRole('dialog', { name: 'Invite team member' })
  await teamDialog.getByLabel('Account username').fill('project-accountant')
  await teamDialog.getByLabel('Staff role').selectOption('DeveloperAccounting')
  await teamDialog.getByLabel('Synthetic Greenfields').check()
  await teamDialog.getByLabel('Synthetic Riverside').check()
  await teamDialog.getByRole('button', { name: 'Create invitations' }).click()
  const links = page.getByRole('region', { name: 'Invitation links' })
  await links.getByLabel('Synthetic Greenfields').waitFor()
  assert.match(await links.getByLabel('Synthetic Riverside').inputValue(), /#tenant=.*&invite=.*&token=/)
  const pending = page.getByRole('region', { name: 'Pending team invitations' })
  await pending.getByRole('button', { name: 'Cancel invitation for project-accountant to Synthetic Greenfields' }).click()
  await page.getByRole('dialog', { name: 'Cancel project invitation' }).getByRole('button', { name: 'Confirm' }).click()
  await page.getByText('Project invitation canceled.', { exact: true }).waitFor()
  await links.getByRole('button', { name: 'Hide links' }).click()
  await matrix.getByRole('button', { name: 'Revoke project-staff access to Synthetic Greenfields' }).click()
  await page.getByRole('dialog', { name: 'Revoke project access' }).getByRole('button', { name: 'Confirm' }).click()
  const staffRow = matrix.getByRole('row', { name: /project-staff/ })
  await staffRow.getByText('Revoked', { exact: true }).waitFor()
  await staffRow.getByText('Active', { exact: true }).waitFor()
  if (screenshotDirectory) {
    await page.evaluate(() => window.scrollTo(0, 0))
    await capture('developer-team-and-access')
    await page.setViewportSize({ width: 390, height: 1150 })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await page.evaluate(() => window.scrollTo(0, 0))
    await page.screenshot({ path: resolve(screenshotDirectory, 'developer-team-mobile-dark.png'), fullPage: true, animations: 'disabled' })
    await page.getByRole('button', { name: 'Dark mode' }).click()
  }
  otherRole = 'DeveloperCustomerCare'
  await page.goto(origin + '/onboarding/')
  await page.getByRole('button', { name: 'Open Developer workspace' }).click()
  await projects.getByRole('rowheader', { name: /Synthetic Riverside/ }).waitFor()
  await projects.getByText('Restricted', { exact: true }).waitFor()
  assert.equal(await navigation.getByRole('button', { name: 'Team and access', exact: true }).count(), 0)
  assert.equal(await page.getByRole('button', { name: 'Invite new buyers', exact: true }).count(), 0)
  assert.equal(await projects.getByRole('rowheader', { name: /Synthetic Greenfields/ }).count(), 0)
  await page.goto(projectOverviewUrl)
  await projectTeam.getByText('2 active accounts', { exact: true }).waitFor()
  assert.equal(await projectTeam.getByText('project-lead', { exact: true }).count(), 0)
  assert.equal(await projectTeam.getByRole('button', { name: 'Manage access' }).count(), 0)
  assert.equal(await selectedProjectMenu.getByRole('button', { name: 'Units and members', exact: true }).count(), 0)
  await page.goto(riversideUrl)
  await checklist.getByText('Synthetic reconciliation packet 42', { exact: false }).waitFor()
  assert.equal(await checklist.getByRole('button', { name: /^Update/ }).count(), 0)
  assert.equal(await navigation.getByRole('button', { name: 'Handover package' }).count(), 0)
  assert.equal(await switcher.locator('option').count(), 1)
  await page.goto(origin + '/onboarding/?project=' + developerRows[0].tenantId + '&view=readiness')
  await page.getByRole('button', { name: 'Open Developer workspace' }).waitFor()
  await page.waitForURL(origin + '/onboarding/')
  assert.equal(await checklist.count(), 0)
  otherRole = 'Treasurer'
  await page.setViewportSize({ width: 1330, height: 960 })
  await page.goto(inventoryUrl)
  await inventory.getByRole('button', { name: 'Record developer payment for R-101' }).click()
  const developerPaymentDialog = page.getByRole('dialog', { name: 'Record developer payment' })
  await developerPaymentDialog.getByLabel('Amount (PHP)').fill('450')
  await developerPaymentDialog.getByLabel('Method').selectOption('Check')
  await developerPaymentDialog.getByLabel('Association BIR invoice number (optional)').fill('TEST-RECEIPT-01')
  await developerPaymentDialog.getByRole('button', { name: 'Post payment' }).click()
  await page.getByText('Developer payment recorded.', { exact: true }).waitFor()
  await inventory.getByRole('button', { name: 'Payment history for R-101' }).click()
  const history = page.getByRole('dialog', { name: 'Developer payment history for R-101' })
  await history.getByText('TEST-RECEIPT-01', { exact: false }).waitFor()
  await capture('developer-dues-payment-history')
  await history.getByRole('button', { name: 'Reverse payment' }).click()
  await history.getByLabel('Reason for reversal').fill('Returned check')
  await history.getByRole('button', { name: 'Confirm reversal' }).click()
  await history.getByText('Reversed', { exact: true }).waitFor()
  await page.goto(handoverUrl)
  await handoverContents.getByText('34', { exact: true }).waitFor()
  assert.equal(await page.getByRole('button', { name: 'View turnover checklist' }).count(), 0)
  const boardSection = page.getByRole('region', { name: 'Incoming board review' })
  await boardSection.getByRole('button', { name: 'Pin package for review' }).click()
  await boardSection.getByText('Board package saved.', { exact: true }).waitFor()
  const reviewDownload = page.waitForEvent('download')
  await boardSection.getByRole('button', { name: 'Download saved package' }).click()
  assert.equal((await reviewDownload).suggestedFilename(), 'handover-board-smoke.zip')
  otherRole = 'AssociationAdmin'
  await page.goto(handoverUrl)
  await boardSection.getByRole('button', { name: 'Verify board signatories' }).click()
  await boardSection.getByLabel('President’s member ID').fill(outgoingUserId)
  await boardSection.getByLabel('Treasurer’s member ID').fill(successorUserId)
  await boardSection.getByLabel('Board resolution reference').fill('Synthetic board resolution 42')
  await boardSection.getByLabel('Approved turnover date').fill('2029-04-02')
  await boardSection.getByRole('button', { name: 'Save verification' }).click()
  await boardSection.getByText('Board signatories verified.', { exact: true }).waitFor()
  assert.equal(await boardSection.getByRole('button', { name: 'Download saved package' }).count(), 0)
  for (const [role, sign] of [['BoardMember', 'president'], ['Treasurer', 'treasurer']]) {
    otherRole = role
    await page.goto(handoverUrl)
    await boardSection.getByRole('button', { name: 'Sign as ' + sign }).click()
    await boardSection.getByLabel('I reviewed and approve this saved package.').check()
    await boardSection.getByRole('button', { name: 'Confirm signature' }).click()
    await boardSection.getByText('Signature recorded.', { exact: true }).waitFor()
  }
  await boardSection.getByText(/Developer access ends/).waitFor()
  if (screenshotDirectory) {
    await page.evaluate(async () => { await document.fonts.ready; document.activeElement?.blur(); window.scrollTo(0, 0) })
    await page.screenshot({ path: resolve(screenshotDirectory, 'developer-board-signoff.png'), fullPage: true, animations: 'disabled' })
    await page.setViewportSize({ width: 390, height: 1150 })
    await page.getByRole('button', { name: 'Dark mode' }).click()
    await boardSection.screenshot({ path: resolve(screenshotDirectory, 'developer-board-signoff-mobile.png'), animations: 'disabled' })
  }
  assert.deepEqual(errors, [])
  console.log('Onboarding browser smoke test passed.')
} finally {
  await browser?.close()
  child.kill()
}
