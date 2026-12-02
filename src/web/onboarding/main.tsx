import { lazy, Suspense, useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactNode } from 'react'
import { createRoot } from 'react-dom/client'
import { ApiError, describe, developerProjectsPath, get, portfolioPath, post } from './api'
import { Units } from './Units'
import { Settings } from './Settings'
import { AuditLog, Members, OfficerWorkspace } from './OfficerWorkspace'
import type { WorkspaceAccess, WorkspacePanel } from './OfficerWorkspace'
import { BrandEndorsement } from './BrandEndorsement'
import { OpeningBalances } from './OpeningBalances'
import { Billing } from './Billing'
import { StatementDirectory } from './UnitStatement'
import type { StatementShortcut } from './UnitStatement'
import { ChargeDisputes } from './ChargeDisputes'
import { PaymentPlans } from './PaymentPlans'
import { Expenses } from './Expenses'
import { Budget } from './Budget'
import { FinanceReports } from './FinanceReports'
import { Transparency } from './Transparency'
import { ComplianceCalendar } from './ComplianceCalendar'
import { Announcements } from './Announcements'
import { PrivacyRequests } from './PrivacyRequests'
import type { PrivacyRequestKind } from './PrivacyRequests'
import { ResidentProfile } from './ResidentProfile'
import { ResidentHome, readCheckoutReturn } from './ResidentHome'
import { MaintenanceRequests } from './MaintenanceRequests'
import type { PropertyPortfolio } from './Portfolio'
import type { DeveloperProjectPortfolio } from './DeveloperProjects'
import { canReadDeveloperInventory, isDeveloperStaff } from './developerRoles'
import { canOpenProjectOperation, isProjectOperation } from './workspaceMenu'
import { PublicVisitorPass, VisitorPasses } from './VisitorPasses'
import { MainGate } from './MainGate'
import './style.css'

const Vendors = lazy(() => import('./Vendors'))
const Portfolio = lazy(() => import('./Portfolio'))
const DeveloperProjects = lazy(() => import('./DeveloperProjects'))
const DeveloperTeam = lazy(() => import('./DeveloperTeam'))
const Turnover = lazy(() => import('./Turnover').then(module => ({ default: module.Turnover })))
const ProjectView = lazy(() => import('./DeveloperProjects').then(module => ({ default: module.ProjectView })))

type Notice = { version: string; hash: string; text: string }
type Session = { completedMfa: boolean }
type InvitationLink = { tenantId: string; id: string; token: string }
type Issued = { tenantId: string; id: string; token?: string; expiresAt: string; delivery?: 'submitted' | 'unconfirmed' }
type Listed = { id: string; username: string; role: string; status: string; expiresAt: string }
type InvitationPage = { items: Listed[]; nextCursor: number | null }

const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
function isProjectPanel(panel?: WorkspacePanel): panel is 'project-overview' | 'project-readiness' | 'project-inventory' | 'project-handover' {
  return panel === 'project-overview' || panel === 'project-readiness' || panel === 'project-inventory' || panel === 'project-handover'
}

function replaceProjectLink(tenant?: string, panel?: WorkspacePanel, includeOperation = false) {
  const url = new URL(location.href)
  const view = isProjectPanel(panel) ? panel.slice('project-'.length)
    : includeOperation && isProjectOperation(panel) ? panel === 'overview' ? 'dashboard' : panel : undefined
  if (tenant && view) {
    url.searchParams.set('project', tenant)
    url.searchParams.set('view', view)
  } else if (url.searchParams.has('project')) {
    url.searchParams.delete('project')
    url.searchParams.delete('view')
  } else return
  history.replaceState(null, '', url)
}
const fragment = new URLSearchParams(location.hash.slice(1))
const rawLink = { tenantId: fragment.get('tenant') ?? '', id: fragment.get('invite') ?? '', token: fragment.get('token') ?? '' }
const hasFragment = location.hash.length > 0
const invitation = uuid.test(rawLink.tenantId) && uuid.test(rawLink.id) && /^[0-9a-f]{64}$/.test(rawLink.token) ? rawLink : null
const isVisitorPassPage = /^\/p\/?$/.test(location.pathname)
if (hasFragment && !isVisitorPassPage) history.replaceState(null, '', location.pathname + location.search)
const roles = ['Owner', 'Resident', 'AuthorizedRepresentative', 'Guard', 'AssociationAdmin', 'Treasurer', 'BuildingAdministrator', 'AdminStaff',
  'BoardMember', 'AuditCommittee', 'PropertyManager', 'DeveloperRepresentative']
const humanize = (role: string) => role.replace(/([a-z])([A-Z])/g, '$1 $2')
const date = (value: string) => new Date(value).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' })

function useAction() {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }
  return { busy, error, setError, run }
}

function Field({ label, children }: { label: string; children: ReactNode }) {
  return <label className="field"><span>{label}</span>{children}</label>
}

function ErrorText({ message }: { message: string }) {
  return message ? <p className="message error" role="alert">{message}</p> : null
}

function formAction(event: FormEvent<HTMLFormElement>, action: (data: FormData) => void) {
  event.preventDefault()
  action(new FormData(event.currentTarget))
}

function SignIn({ onSignedIn, onCancel }: { onSignedIn: () => Promise<void>; onCancel?: () => void }) {
  const [challenge, setChallenge] = useState(false)
  const { busy, error, setError, run } = useAction()
  return <form key={String(challenge)} onSubmit={event => formAction(event, data => void run(async () => {
    if (challenge) {
      await post('/auth/mfa/verify', { code: data.get('code') })
    } else {
      const result = await post<{ requiresMfa: boolean } | undefined>('/auth/login',
        { username: data.get('username'), password: data.get('password') })
      if (result?.requiresMfa) { setChallenge(true); return }
    }
    setChallenge(false)
    await onSignedIn()
  }))}>
    {challenge
      ? <Field label="Authenticator code"><input name="code" required inputMode="numeric" pattern="[0-9]{6}" autoComplete="one-time-code" /></Field>
      : <>
          <Field label="Username"><input name="username" required autoComplete="username" /></Field>
          <Field label="Password"><input name="password" type="password" required autoComplete="current-password" /></Field>
        </>}
    <ErrorText message={error} />
    <div className="actions">
      <button disabled={busy}>{challenge ? 'Verify code' : 'Sign in'}</button>
      {challenge
        ? <button type="button" className="secondary" disabled={busy} onClick={() => { setChallenge(false); setError('') }}>Start over</button>
        : onCancel && <button type="button" className="secondary" disabled={busy} onClick={onCancel}>Back</button>}
    </div>
  </form>
}

function MfaSetup({ onComplete }: { onComplete: () => Promise<void> }) {
  const [setup, setSetup] = useState<{ sharedKey: string; issuer: string }>()
  const { busy, error, run } = useAction()
  return <form key={setup?.sharedKey ?? 'password'} onSubmit={event => formAction(event, data => void run(async () => {
    if (!setup) {
      setSetup(await post('/auth/mfa/setup', { password: data.get('password') }))
      return
    }
    await post('/auth/mfa/enable', { code: data.get('code') })
    await onComplete()
  }))}>
    {setup ? <>
      <p>In your authenticator app, add a time-based account for {setup.issuer} using this setup key.</p>
      <code className="setup-key">{setup.sharedKey}</code>
      <Field label="Authenticator code"><input name="code" required inputMode="numeric" pattern="[0-9]{6}" autoComplete="one-time-code" /></Field>
    </> : <Field label="Confirm your password"><input name="password" type="password" required autoComplete="current-password" /></Field>}
    <ErrorText message={error} />
    <button disabled={busy}>{setup ? 'Enable MFA' : 'Show setup key'}</button>
  </form>
}

function Recovery({ onExit }: { onExit: () => void }) {
  const [kind, setKind] = useState<'password' | 'mfa'>('password')
  const [complete, setComplete] = useState(false)
  const { busy, error, setError, run } = useAction()
  return <>
    <h1>{complete ? 'Recovery complete' : 'Recover your account'}</h1>
    {complete ? <>
      <p>{kind === 'mfa' ? 'Sign in with your current password and set up a new authenticator.'
        : 'Sign in with your new password. Use your existing authenticator if prompted.'}</p>
      <button type="button" onClick={onExit}>Back to sign-in</button>
    </> : <form key={kind} onSubmit={event => formAction(event, data => void run(async () => {
      await post('/auth/recovery/' + kind, {
        username: data.get('username'), code: data.get('code'), password: data.get('password'),
      })
      setComplete(true)
    }))}>
      <p>Contact your KomunidadPH support operator to verify your account and get a recovery code.</p>
      <Field label="What do you need to recover?"><select value={kind} disabled={busy}
        onChange={event => { setKind(event.target.value === 'mfa' ? 'mfa' : 'password'); setError('') }}>
        <option value="password">Password</option>
        <option value="mfa">Authenticator</option>
      </select></Field>
      <Field label="Username"><input name="username" required autoComplete="username" /></Field>
      <Field label="Recovery code"><input name="code" type="password" required pattern="[0-9a-fA-F]{64}"
        autoComplete="off" spellCheck={false} /></Field>
      <Field label={kind === 'mfa' ? 'Current password' : 'New password'}>
        <input name="password" type="password" required minLength={kind === 'password' ? 12 : undefined}
          autoComplete={kind === 'mfa' ? 'current-password' : 'new-password'} />
        {kind === 'password' && <small>Use at least 12 characters with uppercase and lowercase letters, a number, and a symbol.</small>}
      </Field>
      <ErrorText message={error} />
      <div className="actions">
        <button disabled={busy}>{kind === 'mfa' ? 'Reset authenticator' : 'Reset password'}</button>
        <button type="button" className="secondary" disabled={busy} onClick={onExit}>Back</button>
      </div>
    </form>}
  </>
}

function NoticeText({ notice }: { notice: Notice }) {
  return <details open><summary>Privacy notice · {notice.version}</summary><p className="notice">{notice.text}</p></details>
}

function Enrollment({ link }: { link: InvitationLink }) {
  const [step, setStep] = useState<'accept' | 'sign-in-existing' | 'sign-in-new' | 'enroll-mfa' | 'complete'>('accept')
  const [notice, setNotice] = useState<Notice>()
  const [noticeError, setNoticeError] = useState('')
  const [existingSession, setExistingSession] = useState<Session>()
  const [requiresMfa, setRequiresMfa] = useState(false)
  const { busy, error, setError, run } = useAction()

  useEffect(() => {
    void get<Notice>('/privacy-notice').then(setNotice).catch(error => setNoticeError(describe(error)))
    void get<Session>('/auth/me').then(setExistingSession).catch(() => {})
  }, [])

  async function finish(mfa: boolean) {
    const session = await get<Session>('/auth/me')
    setStep(mfa && !session.completedMfa ? 'enroll-mfa' : 'complete')
  }

  return <>
    <h1>{step === 'complete' ? 'Invitation accepted' : step === 'enroll-mfa' ? 'Set up your authenticator'
      : step.startsWith('sign-in') ? 'Sign in' : 'Accept your invitation'}</h1>
    {step === 'accept' && <>
      <p>Use the username provided with your invitation.</p>
      <ErrorText message={noticeError} />
      {notice && <form onSubmit={event => formAction(event, data => void run(async () => {
        try {
          const result = await post<{ requiresMfa: boolean }>('/invitations/accept?details=true', {
            tenantId: link.tenantId, invitationId: link.id, token: link.token,
            username: data.get('username'), password: data.get('password'), privacyNoticeVersion: notice.version,
          })
          setRequiresMfa(result.requiresMfa)
          if (existingSession) setStep(result.requiresMfa && !existingSession.completedMfa ? 'enroll-mfa' : 'complete')
          else setStep('sign-in-new')
        } catch (cause) {
          if (cause instanceof ApiError && cause.code === 'invitation.sign_in_required') setStep('sign-in-existing')
          else throw cause
        }
      }))}>
        <Field label="Invited username"><input name="username" required autoComplete="username" /></Field>
        {!existingSession && <Field label="Create a password">
          <input name="password" type="password" required minLength={12} autoComplete="new-password" />
          <small>Use at least 12 characters with uppercase and lowercase letters, a number, and a symbol.</small>
        </Field>}
        <NoticeText notice={notice} />
        <label className="check"><input type="checkbox" required /> I acknowledge the privacy notice.</label>
        <ErrorText message={error} />
        <div className="actions">
          <button disabled={busy}>Accept invitation</button>
          <button type="button" className="secondary" disabled={busy} onClick={() => {
            setError(''); setStep('sign-in-existing')
          }}>{existingSession ? 'Switch account' : 'Sign in to an existing account'}</button>
        </div>
      </form>}
    </>}
    {step === 'sign-in-existing' && <SignIn onCancel={() => setStep('accept')}
      onSignedIn={async () => { setExistingSession(await get<Session>('/auth/me')); setStep('accept') }} />}
    {step === 'sign-in-new' && <SignIn onSignedIn={() => finish(requiresMfa)} />}
    {step === 'enroll-mfa' && <><p>Your role requires MFA before you can access association tools.</p><MfaSetup onComplete={() => finish(true)} /></>}
    {step === 'complete' && <p>Your association membership is set up.</p>}
  </>
}

function AdminInvitations({ tenant, initialPage }: { tenant: string; initialPage: InvitationPage }) {
  const [page, setPage] = useState(initialPage)
  const [method, setMethod] = useState('email')
  const [role, setRole] = useState('Owner')
  const [issued, setIssued] = useState<Issued>()
  const { busy, error, run } = useAction()
  const base = '/associations/' + tenant + '/invitations'
  const manualLink = issued?.token
    ? location.origin + location.pathname + '#tenant=' + issued.tenantId + '&invite=' + issued.id + '&token=' + issued.token
    : null
  async function refresh() { setPage(await get<InvitationPage>(base)) }
  return <>
    <h1>Invite a member</h1>
    <form onSubmit={event => formAction(event, data => void run(async () => {
      setIssued(undefined)
      const term = String(data.get('endsAt') ?? '')
      const grant = {
        username: data.get('username'), role,
        endsAt: term ? new Date(term).toISOString() : null, purpose: data.get('purpose'),
      }
      setIssued(method === 'email' ? await post<Issued>(base + '/email', { email: data.get('email'), invitation: grant })
        : await post<Issued>(base, grant))
      await refresh()
    }))}>
      <Field label="Account username"><input name="username" required pattern="[A-Za-z0-9._\-]{3,64}" autoComplete="off" /></Field>
      <div className="grid">
        <Field label="Role"><select value={role} onChange={event => setRole(event.target.value)}>
          {roles.map(role => <option key={role} value={role}>{humanize(role)}</option>)}
        </select></Field>
        <Field label="Purpose"><select name="purpose">
          <option value="onboarding">Onboarding</option><option value="officer_turnover">Officer turnover</option><option value="role_change">Role change</option>
        </select></Field>
      </div>
      {![ 'Owner', 'Resident', 'Guard' ].includes(role) &&
        <Field label="Term ends (local time)"><input type="datetime-local" name="endsAt" required /></Field>}
      <Field label="Delivery"><select value={method} onChange={event => setMethod(event.target.value)}>
        <option value="email">Email invitation</option><option value="manual">Create a link to share</option>
      </select></Field>
      {method === 'email' && <Field label="Recipient email"><input name="email" type="email" required autoComplete="off" /></Field>}
      <ErrorText message={error} />
      <button disabled={busy}>{method === 'email' ? 'Send invitation' : 'Create invitation link'}</button>
    </form>
    {issued && <div className="message" role="status">
      <p>{issued.delivery === 'submitted' ? 'Invitation submitted to the mail relay.'
        : issued.delivery === 'unconfirmed' ? 'Email delivery could not be confirmed. Share the link below if needed.'
        : 'Invitation link created.'} Expires {date(issued.expiresAt)}.</p>
      {manualLink && <Field label="Private invitation link">
        <input value={manualLink} readOnly onFocus={event => event.target.select()} />
      </Field>}
    </div>}
    <h2>Invitations</h2>
    {page.items.length === 0 ? <p>No invitations yet.</p> : <ul className="invites">
      {page.items.map(item => <li key={item.id}>
        <div><strong>{item.username}</strong><small>{humanize(item.role)} · {item.status} · {date(item.expiresAt)}</small></div>
        {item.status === 'pending' && <button type="button" className="secondary" disabled={busy}
          onClick={() => void run(async () => { await post(base + '/' + item.id + '/revoke', {}); setIssued(undefined); await refresh() })}>Revoke</button>}
      </li>)}
    </ul>}
    {page.nextCursor !== null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
      const more = await get<InvitationPage>(base + '?after=' + page.nextCursor)
      setPage({ ...more, items: [...page.items, ...more.items] })
    })}>Load more</button>}
  </>
}

function EntryLayout({ children }: { children: ReactNode }) {
  return <div className="entry-main"><header><span className="brand-mark" aria-hidden="true">K</span> KomunidadPH</header>
    <main className="panel">{children}</main>
    <BrandEndorsement />
  </div>
}

function Invitations({ tenant }: { tenant: string }) {
  const [page, setPage] = useState<InvitationPage>()
  const [error, setError] = useState('')
  useEffect(() => {
    let mounted = true
    void get<InvitationPage>('/associations/' + tenant + '/invitations')
      .then(result => { if (mounted) setPage(result) }).catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [tenant])
  return page ? <AdminInvitations tenant={tenant} initialPage={page} />
    : error ? <ErrorText message={error} /> : <p role="status">Loading invitations…</p>
}

function Administration() {
  const initialTenant = new URLSearchParams(location.search).get('association') ?? ''
  const [linkedProject] = useState(() => {
    const params = new URLSearchParams(location.search)
    const id = params.get('project') ?? ''
    const view = params.get('view') ?? ''
    const candidate = `project-${view}` as WorkspacePanel
    const operation = view === 'dashboard' ? 'overview' : view
    const panel = isProjectPanel(candidate) ? candidate : isProjectOperation(operation) ? operation : 'project-overview'
    return uuid.test(id) ? { id, panel } as const : undefined
  })
  const attemptedProject = useRef(false)
  const attemptedCheckoutReturn = useRef(false)
  const [checkoutReturn] = useState(readCheckoutReturn)
  const [selectedTenant, setSelectedTenant] = useState(initialTenant)
  const [boundTenant, setBoundTenant] = useState<string | null>()
  const [contextError, setContextError] = useState('')
  const tenant = boundTenant ?? selectedTenant
  const [active, setActive] = useState<{ tenant: string; access: WorkspaceAccess; selection: number; initialPanel?: WorkspacePanel }>()
  const [portfolio, setPortfolio] = useState<PropertyPortfolio>()
  const [developerPortfolio, setDeveloperPortfolio] = useState<DeveloperProjectPortfolio>()
  const [signedIn, setSignedIn] = useState<boolean>()
  const [notice, setNotice] = useState<Notice>()
  const [noticeNavigation, setNoticeNavigation] = useState<{ panel?: WorkspacePanel; projectLink: boolean }>()
  const [privacyShortcut, setPrivacyShortcut] = useState<PrivacyRequestKind>()
  const [statementShortcut, setStatementShortcut] = useState<StatementShortcut>()
  const [setupMfa, setSetupMfa] = useState(false)
  const [completedMfa, setCompletedMfa] = useState(false)
  const [recovering, setRecovering] = useState(false)
  const { busy, error, run } = useAction()

  useEffect(() => {
    void get<{ tenantId: string } | undefined>('/association-context')
      .then(context => setBoundTenant(context?.tenantId ?? null))
      .catch(error => setContextError(describe(error)))
    void get<Session>('/auth/me').then(session => {
      setCompletedMfa(session.completedMfa)
      setSignedIn(true)
    }).catch(() => setSignedIn(false))
  }, [])

  async function open(id: string, initialPanel?: WorkspacePanel, projectLink = false) {
    if (!uuid.test(id)) throw new ApiError(400, '')
    try {
      const access = await get<WorkspaceAccess>('/associations/' + id + '/workspace')
      const developerSelection = isProjectPanel(initialPanel) || initialPanel === 'developer-projects'
      const projectOperation = projectLink && isProjectOperation(initialPanel)
      const allowed = !initialPanel || (projectOperation ? canOpenProjectOperation(access, initialPanel)
        : initialPanel === 'project-handover' ? access.canReadDeveloperHandover :
        initialPanel === 'project-inventory' ? access.roles.some(canReadDeveloperInventory) : developerSelection
        ? access.roles.some(role => role === 'DeveloperRepresentative' || isDeveloperStaff(role))
        : initialPanel === 'team-and-access' ? access.roles.includes('DeveloperRepresentative') : access.roles.includes('PropertyManager'))
      if (!allowed || (isProjectPanel(initialPanel) && !access.hasDeveloperProject)) {
        throw new ApiError(403, 'tenant.access_denied')
      }
      const checkoutPanel = readCheckoutReturn()?.tenant === id && access.roles.some(role => role === 'Owner' || role === 'Resident')
        ? 'resident-home' : undefined
      setActive(current => ({ tenant: id, access, initialPanel: initialPanel ?? checkoutPanel, selection: (current?.selection ?? 0) + 1 }))
      setSelectedTenant(id)
      setPortfolio(undefined)
      setDeveloperPortfolio(undefined)
      setNotice(undefined)
      setNoticeNavigation(undefined)
      if (boundTenant === null) replaceProjectLink(id, initialPanel, projectOperation)
    } catch (error) {
      if (error instanceof ApiError && error.code === 'privacy.acknowledgment_required') {
        const current = await get<Notice>('/privacy-notice')
        setSelectedTenant(id)
        setActive(undefined)
        setPortfolio(undefined)
        setDeveloperPortfolio(undefined)
        setNoticeNavigation({ panel: initialPanel, projectLink })
        setNotice(current)
        if (boundTenant === null) replaceProjectLink(id, initialPanel, projectLink)
      } else if (error instanceof ApiError && error.status === 401) {
        setActive(undefined)
        setPortfolio(undefined)
        setDeveloperPortfolio(undefined)
        setNotice(undefined)
        setNoticeNavigation(undefined)
        setSignedIn(false)
      } else throw error
    }
  }

  useEffect(() => {
    if (boundTenant !== null || !signedIn || !completedMfa || !linkedProject || attemptedProject.current) return
    attemptedProject.current = true
    void run(async () => {
      try { await open(linkedProject.id, linkedProject.panel, true) }
      catch (cause) {
        if (cause instanceof ApiError && (cause.status === 403 || cause.status === 404)) replaceProjectLink()
        throw cause
      }
    })
  }, [boundTenant, signedIn, completedMfa, linkedProject])

  useEffect(() => {
    if (boundTenant === undefined || !signedIn || !checkoutReturn || linkedProject ||
      (boundTenant && boundTenant !== checkoutReturn.tenant) || attemptedCheckoutReturn.current) return
    attemptedCheckoutReturn.current = true
    void run(() => open(checkoutReturn.tenant))
  }, [boundTenant, signedIn, checkoutReturn, linkedProject])

  async function openDirectory<T>(path: string, show: (result: T) => void) {
    try { show(await get<T>(path)) }
    catch (error) {
      if (error instanceof ApiError && error.status === 401) setSignedIn(false)
      else throw error
    }
  }

  function renderPortfolio(initial?: PropertyPortfolio) {
    return <Suspense fallback={<p role="status">Loading portfolio…</p>}>
      <Portfolio initial={initial} onOpen={open} />
    </Suspense>
  }

  function renderProjects(manage: boolean, initial?: DeveloperProjectPortfolio, onRefresh?: (data: DeveloperProjectPortfolio) => void) {
    return <Suspense fallback={<p role="status">Loading projects…</p>}>
      <DeveloperProjects key={manage ? 'manage' : 'all'} manage={manage} initial={initial} onOpen={open} onRefresh={onRefresh} />
    </Suspense>
  }

  function renderTeam() {
    return <Suspense fallback={<p role="status">Loading team assignments…</p>}><DeveloperTeam onOpen={open} /></Suspense>
  }

  if (boundTenant === undefined) return <EntryLayout>
    <h1>Association workspace</h1>
    {contextError ? <><ErrorText message={contextError} /><button onClick={() => location.reload()}>Reload</button></>
      : <p role="status">Checking association…</p>}
  </EntryLayout>
  if (recovering) return <EntryLayout><Recovery onExit={() => { setRecovering(false); setSignedIn(false) }} /></EntryLayout>
  if (portfolio) return <OfficerWorkspace bound={false} onExit={() => setPortfolio(undefined)} renderPanel={() => renderPortfolio(portfolio)} />
  if (developerPortfolio) return <OfficerWorkspace bound={false} developer canManageDeveloperTeam={developerPortfolio.canManageTeam}
    onExit={() => setDeveloperPortfolio(undefined)} renderPanel={panel => panel === 'team-and-access'
      ? renderTeam() : renderProjects(panel === 'manage-projects', developerPortfolio, setDeveloperPortfolio)} />
  if (active) return <OfficerWorkspace key={active.tenant + ':' + active.selection} tenant={active.tenant} access={active.access} bound={Boolean(boundTenant)}
    initialPanel={active.initialPanel} onExit={() => {
      replaceProjectLink()
      setActive(undefined)
      setPrivacyShortcut(undefined)
      setStatementShortcut(undefined)
    }}
    onPanelChange={panel => {
      if (panel !== 'privacy') setPrivacyShortcut(undefined)
      if (panel !== 'statement') setStatementShortcut(undefined)
      if (!boundTenant) replaceProjectLink(active.tenant, panel, canOpenProjectOperation(active.access, panel))
    }}
    renderPanel={(panel, openPanel) => {
      switch (panel) {
        case 'portfolio': return renderPortfolio()
        case 'developer-projects': return renderProjects(false)
        case 'manage-projects': return renderProjects(true)
        case 'team-and-access': return renderTeam()
        case 'project-overview':
        case 'project-readiness':
        case 'project-inventory':
        case 'project-handover': return <Suspense fallback={<p role="status">Loading project…</p>}>
          <ProjectView tenant={active.tenant} name={active.access.name} panel={panel}
            onOpen={!boundTenant && active.access.roles.some(role => role === 'DeveloperRepresentative' || isDeveloperStaff(role)) ? open : undefined}
            onHandover={active.access.canReadDeveloperHandover ? () => openPanel('project-handover') : undefined}
            onManageTeam={!boundTenant && active.access.roles.includes('DeveloperRepresentative') ? () => openPanel('team-and-access') : undefined}
            onReadiness={active.access.roles.some(role => role === 'DeveloperRepresentative' || isDeveloperStaff(role))
              ? () => openPanel('project-readiness') : undefined} />
        </Suspense>
        case 'invitations': return <Invitations tenant={active.tenant} />
        case 'members': return <Members tenant={active.tenant} access={active.access} />
        case 'turnover': return <Suspense fallback={<p role="status">Loading officer turnover…</p>}><Turnover tenant={active.tenant} /></Suspense>
        case 'units': return <Units tenant={active.tenant} associationType={active.access.associationType} canOfferPlan={active.access.canManagePaymentPlans}
          onImport={active.access.canReadOpeningBalances ? () => openPanel('opening-balances') : undefined} />
        case 'opening-balances': return <OpeningBalances tenant={active.tenant} canSignOff={active.access.canSignOffOpeningBalances} />
        case 'billing': return <Billing tenant={active.tenant} canPropose={active.access.canProposeBillingRates}
          canPost={active.access.canPostBillingRuns} />
        case 'resident-home': return <ResidentHome tenant={active.tenant} association={active.access.name}
          onStatement={shortcut => { setStatementShortcut(shortcut); openPanel('statement') }}
          onTransparency={active.access.canReadTransparency ? () => openPanel('transparency') : undefined}
          onAnnouncements={active.access.canReadAnnouncements ? () => openPanel('announcements') : undefined} />
        case 'statement': return <StatementDirectory tenant={active.tenant} canOfferPlan={active.access.canManagePaymentPlans}
          shortcut={statementShortcut} />
        case 'disputes': return <ChargeDisputes tenant={active.tenant} />
        case 'payment-plans': return <PaymentPlans tenant={active.tenant} />
        case 'collections': return <StatementDirectory tenant={active.tenant} collections canOfferPlan={active.access.canManagePaymentPlans} />
        case 'settings': return <Settings tenant={active.tenant} />
        case 'approvals': return <>
          <Settings key="approvals" tenant={active.tenant} approvalsOnly />
          {active.access.roles.includes('BoardMember') && <Expenses tenant={active.tenant} boardQueue />}
        </>
        case 'expenses': return <Expenses tenant={active.tenant} canSubmit={active.access.roles.includes('Treasurer')} />
        case 'budget': return <Budget tenant={active.tenant} canPropose={active.access.roles.includes('Treasurer')} />
        case 'reports': return <FinanceReports tenant={active.tenant} associationType={active.access.associationType}
          canReadUnitStanding={active.access.roles.includes('BoardMember')} canReconcile={active.access.roles.includes('Treasurer')}
          userId={active.access.userId} />
        case 'transparency': return <Transparency tenant={active.tenant} canPublish={active.access.roles.includes('BoardMember')} />
        case 'compliance': return <ComplianceCalendar tenant={active.tenant} canManage={active.access.canManageCompliance} />
        case 'announcements': return <Announcements tenant={active.tenant} canPublish={active.access.canPublishAnnouncements} />
        case 'privacy': return <PrivacyRequests tenant={active.tenant} canSubmit={active.access.canSubmitPrivacyRequests}
          canReview={active.access.canReviewPrivacyRequests} userId={active.access.userId} initialKind={privacyShortcut} />
        case 'profile': return <ResidentProfile tenant={active.tenant} association={active.access.name} onRequest={kind => {
          setPrivacyShortcut(kind)
          openPanel('privacy')
        }} />
        case 'visitors': return <VisitorPasses key={active.tenant} tenant={active.tenant} />
        case 'maintenance': return <MaintenanceRequests key={active.tenant + ':review'} tenant={active.tenant} review />
        case 'maintenance-self': return <MaintenanceRequests key={active.tenant + ':self'} tenant={active.tenant} />
        case 'vendors': return <Suspense fallback={<p role="status">Loading vendors…</p>}>
          <Vendors key={active.tenant} tenant={active.tenant} canManage={active.access.canReviewMaintenance} />
        </Suspense>
        case 'gate': return <MainGate key={active.tenant} tenant={active.tenant} />
        case 'audit': return <AuditLog tenant={active.tenant} />
      }
    }} />
  return <EntryLayout>
    <h1>Association workspace</h1>
    {signedIn === undefined && <p role="status">Checking sign-in…</p>}
    {signedIn === false && <><SignIn onSignedIn={async () => {
      setCompletedMfa((await get<Session>('/auth/me')).completedMfa)
      setSignedIn(true)
      if ((!readCheckoutReturn() || attemptedCheckoutReturn.current) && uuid.test(tenant) &&
        (!linkedProject || boundTenant || attemptedProject.current)) await run(() => open(tenant))
    }} /><button type="button" className="secondary recovery-link" onClick={() => setRecovering(true)}>Recover your account</button></>}
    {signedIn && setupMfa && <MfaSetup onComplete={async () => {
      setCompletedMfa(true); setSetupMfa(false)
      if (uuid.test(tenant) && (!linkedProject || boundTenant || attemptedProject.current)) await run(() => open(tenant))
    }} />}
    {signedIn && !setupMfa && (notice ? <form onSubmit={event => formAction(event, () => void run(async () => {
      await post('/associations/' + tenant + '/privacy-notice/acknowledge', { version: notice.version, hash: notice.hash })
      await open(tenant, noticeNavigation?.panel, noticeNavigation?.projectLink)
    }))}>
      <NoticeText notice={notice} />
      <label className="check"><input type="checkbox" required /> I acknowledge the privacy notice.</label>
      <button disabled={busy}>Acknowledge and continue</button>
    </form> : <form onSubmit={event => formAction(event, () => void run(() => open(tenant)))}>
      {!boundTenant && <Field label="Association UUID"><input required value={tenant}
        onChange={event => setSelectedTenant(event.target.value.trim())} pattern={uuid.source.slice(1, -1).replaceAll('a-f', 'a-fA-F')} /></Field>}
      <div className="actions">
        <button disabled={busy}>Open workspace</button>
        {!boundTenant && completedMfa && <>
          <button type="button" className="secondary" disabled={busy}
            onClick={() => void run(() => openDirectory<PropertyPortfolio>(portfolioPath, setPortfolio))}>Open property manager portfolio</button>
          <button type="button" className="secondary" disabled={busy}
            onClick={() => void run(() => openDirectory<DeveloperProjectPortfolio>(developerProjectsPath, setDeveloperPortfolio))}>Open Developer workspace</button>
        </>}
        {!completedMfa && <button type="button" className="secondary" disabled={busy} onClick={() => setSetupMfa(true)}>Set up MFA</button>}
      </div>
    </form>)}
    <ErrorText message={error} />
  </EntryLayout>
}

createRoot(document.getElementById('root')!).render(
  isVisitorPassPage ? <EntryLayout><PublicVisitorPass /></EntryLayout>
    : invitation ? <EntryLayout><Enrollment link={invitation} /></EntryLayout> : hasFragment
    ? <EntryLayout><h1>Invalid invitation link</h1><p>Ask your association administrator for a new invitation.</p></EntryLayout>
    : <Administration />,
)
