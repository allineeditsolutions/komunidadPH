import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { describe, get, post } from './api'
import { WorkspaceDashboard } from './WorkspaceDashboard'
import { BrandEndorsement } from './BrandEndorsement'
import { developerMenu, getWorkspaceMenu, portfolioMenu } from './workspaceMenu'
import { developerRoleLabel, isDeveloperStaff } from './developerRoles'

export type WorkspaceAccess = { name: string; associationType: string; roles: string[]; canManageMembers: boolean;
  canManageUnits: boolean; canManageTurnover: boolean; canReadSettings: boolean; canApproveSettings: boolean; canReadAudit: boolean;
  canReadOpeningBalances: boolean; canSignOffOpeningBalances: boolean;
  canReadBillingRates: boolean; canProposeBillingRates: boolean; canPostBillingRuns: boolean;
  canReadUnitStatements: boolean; canPostOfficePayments: boolean; canReadFinanceDashboard: boolean;
  canReviewChargeDisputes: boolean; canManagePaymentPlans: boolean; canReadExpenses: boolean; canReadBudgets: boolean;
  canReadFinanceReports: boolean; canReadTransparency: boolean; canReadCompliance: boolean; canManageCompliance: boolean;
  canReadAnnouncements: boolean; canPublishAnnouncements: boolean;
  canSubmitPrivacyRequests: boolean; canReviewPrivacyRequests: boolean;
  canManageVisitorPasses: boolean;
  canOperateGate: boolean;
  canSubmitMaintenance: boolean; canReviewMaintenance: boolean; canReadVendors: boolean; hasDeveloperProject?: boolean;
  canReadDeveloperHandover?: boolean;
  userId: string; manageableRoles: string[] }
export type WorkspacePanel = 'overview' | 'invitations' | 'members' | 'units' | 'turnover' | 'settings' | 'audit' | 'approvals'
  | 'opening-balances' | 'billing' | 'statement' | 'collections' | 'disputes' | 'payment-plans' | 'expenses' | 'budget' | 'reports' | 'transparency' | 'compliance' | 'announcements' | 'privacy' | 'visitors' | 'gate' | 'maintenance' | 'maintenance-self' | 'vendors' | 'portfolio'
  | 'developer-projects' | 'manage-projects' | 'project-overview' | 'project-readiness' | 'project-inventory' | 'project-handover' | 'team-and-access' | 'profile'
  | 'resident-home'
const title = (value: string) => isDeveloperStaff(value) ? developerRoleLabel(value) : value.replace(/([a-z])([A-Z])/g, '$1 $2')

export function OfficerWorkspace({ tenant, access, onExit, bound, initialPanel, developer, canManageDeveloperTeam = true, onPanelChange, renderPanel }: (
  { tenant: string; access: WorkspaceAccess } | { tenant?: never; access?: never }
) & { onExit: () => void; bound: boolean; initialPanel?: WorkspacePanel; developer?: boolean; canManageDeveloperTeam?: boolean;
  onPanelChange?: (panel: WorkspacePanel) => void
  renderPanel: (panel: WorkspacePanel, open: (panel: WorkspacePanel) => void) => ReactNode }) {
  const menu = access ? getWorkspaceMenu(access, !bound) : developer ? developerMenu(canManageDeveloperTeam) : portfolioMenu
  const panels = menu.flatMap(group => group.items)
  const firstPanel = panels.find(item => item.panel)?.panel
  const [panel, setPanel] = useState<WorkspacePanel>(() =>
    initialPanel && panels.some(item => item.panel === initialPanel) ? initialPanel : firstPanel ?? 'overview')
  const [openedInvitations, setOpenedInvitations] = useState(false)
  const [theme, setTheme] = useState<'light' | 'dark'>(() => matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light')
  const main = useRef<HTMLElement>(null)
  useEffect(() => { if (initialPanel) main.current?.focus() }, [initialPanel])

  function open(next: WorkspacePanel) {
    if (next === 'invitations') setOpenedInvitations(true)
    setPanel(next)
    onPanelChange?.(next)
    main.current?.focus()
  }

  return <div className="office" data-theme={theme}>
    <button className="skip-workspace" type="button" onClick={() => main.current?.focus()}>Skip to workspace content</button>
    <header className="office-bar">
      <div className="office-brand"><span className="brand-mark" aria-hidden="true">K</span> KomunidadPH</div>
      <div className="office-association"><strong>{access?.name ?? (developer ? 'Developer workspace' : 'Property manager portfolio')}</strong>
        {access && <small>{access.roles.map(title).join(' · ')}</small>}</div>
      <div className="office-actions">
        <button type="button" className="secondary" aria-label="Dark mode" aria-pressed={theme === 'dark'}
          onClick={() => setTheme(theme === 'light' ? 'dark' : 'light')}>Dark mode</button>
        <button type="button" className="secondary" onClick={onExit}>
          {bound || !access ? 'Back to association tools' : 'Change association'}</button>
      </div>
    </header>
    <div className="office-layout">
      <nav className="office-nav" aria-label="Association workspace">
        {menu.map(group => <div key={group.group} className="office-nav-group">
          <span>{group.label}</span>
          {group.items.map(({ id, panel: target, label }) => target
            ? <button key={id} type="button" aria-current={panel === target ? 'page' : undefined} onClick={() => open(target)}>{label}</button>
            : <button key={id} type="button" disabled>{label}<small>Planned</small></button>)}
        </div>)}
      </nav>
      <main id="workspace-main" ref={main} tabIndex={-1} className="office-main">
        {openedInvitations && access?.canManageMembers && <section className="office-card office-content" hidden={panel !== 'invitations'}>
          {renderPanel('invitations', open)}
        </section>}
        {!firstPanel ? <div className="office-heading"><h1>{access?.name}</h1><p>The tools for this workspace are planned.</p></div>
          : panel === 'overview' && access ? <WorkspaceDashboard tenant={tenant} access={access} open={open} />
          : panel === 'approvals' || panel === 'audit' || panel === 'opening-balances' || panel === 'billing'
            || panel === 'statement' || panel === 'collections' || panel === 'portfolio' ||
            panel === 'developer-projects' || panel === 'manage-projects' || panel === 'project-overview' ||
            panel === 'team-and-access' || panel === 'project-readiness' || panel === 'project-inventory' ||
            panel === 'project-handover' || panel === 'profile' || panel === 'resident-home' ? renderPanel(panel, open)
          : panel !== 'invitations' && <section className="office-card office-content">{renderPanel(panel, open)}</section>}
      </main>
    </div>
    <BrandEndorsement />
  </div>
}

type AuditItem = { sequence: number; event: {
  action?: string; entity?: string; entityId?: string | null; actorId?: string | null; occurredAtMicros?: number
} }
type AuditPage = { items: AuditItem[]; nextCursor: number | null; through: number }
const auditDate = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' })

export function AuditLog({ tenant }: { tenant: string }) {
  const [page, setPage] = useState<AuditPage>()
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [search, setSearch] = useState('')
  const path = '/associations/' + tenant + '/audit-events'

  useEffect(() => {
    let mounted = true
    void get<AuditPage>(path).then(result => { if (mounted) setPage(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [path])

  async function loadMore() {
    if (!page?.nextCursor) return
    setBusy(true)
    setError('')
    try {
      const next = await get<AuditPage>(`${path}?after=${page.nextCursor}&through=${page.through}`)
      setPage({ ...next, items: [...page.items, ...next.items] })
    } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  const query = search.trim().toLowerCase()
  const rows = page?.items.map(({ sequence, event }) => {
    const time = event.occurredAtMicros == null ? undefined : new Date(event.occurredAtMicros / 1000)
    return {
      sequence, time, when: time ? auditDate.format(time) : 'Unavailable',
      who: event.actorId ?? 'Not recorded', action: event.action?.replace(/[._]/g, ' ') ?? 'Audit event',
      entity: [event.entity, event.entityId].filter(Boolean).join(' · '),
    }
  }).filter(row => [row.when, row.who, row.action, row.entity, String(row.sequence)]
    .some(value => value.toLowerCase().includes(query)))

  return <>
    <div className="office-heading"><h1>Audit log</h1><p>Review recorded actions, their actors, and when they occurred.</p></div>
    {error && <p className="message error" role="alert">{error}</p>}
    {!page && !error && <p role="status">Loading audit history…</p>}
    {page && <section className="office-card review-panel">
      {page.items.length > 0 && <div className="unit-toolbar">
        <label className="field">Search loaded events<input type="search" value={search}
          placeholder="Action, actor, or record" onChange={event => setSearch(event.target.value)} /></label>
        <small aria-live="polite">{rows?.length} of {page.items.length} loaded events shown</small>
      </div>}
      {rows?.length ? <div className="audit-table-wrap" tabIndex={0} role="region" aria-label="Audit events table">
        <table className="audit-table" aria-label="Audit events">
          <thead><tr><th scope="col">When</th><th scope="col">Who</th><th scope="col">Action</th><th scope="col">Details</th></tr></thead>
          <tbody>{rows.map(row => <tr key={row.sequence}>
            <td>{row.time ? <time dateTime={row.time.toISOString()}>{row.when}</time> : row.when}</td>
            <td>{row.who}</td><td><strong>{row.action}</strong></td>
            <td>{row.entity && <div>{row.entity}</div>}<small>Sequence {row.sequence}</small></td>
          </tr>)}</tbody>
        </table>
      </div> : <p>{page.items.length ? 'No matching events on the loaded pages.' : 'No audit events yet.'}</p>}
      {page.nextCursor != null && <button className="secondary" type="button" disabled={busy}
        onClick={() => void loadMore()}>Load more audit events</button>}
    </section>}
  </>
}

type Membership = { userId: string; role: string; startsAt: string; endsAt: string | null; isRevoked: boolean }
type MembershipPage = { items: Membership[]; nextCursor: number | null }

export function Members({ tenant, access }: { tenant: string; access: WorkspaceAccess }) {
  const path = '/associations/' + tenant + '/memberships'
  const [page, setPage] = useState<MembershipPage>()
  const [selected, setSelected] = useState<Membership>()
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    let mounted = true
    void get<MembershipPage>(path).then(result => { if (mounted) setPage(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [path])

  async function run(action: () => Promise<void>) {
    setError(''); setStatus(''); setBusy(true)
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  return <>
    <h1>Members</h1>
    {page && (page.items.length > 0 ? <ul className="invites">
      {page.items.map(member => <li key={member.userId + member.role}>
        <div><strong>{title(member.role)}</strong><small>{member.userId}</small><small>{member.isRevoked ? 'Revoked'
          : member.endsAt && Date.parse(member.endsAt) <= Date.now() ? 'Expired'
            : Date.parse(member.startsAt) > Date.now() ? 'Scheduled' : 'Active'}</small></div>
        {!member.isRevoked && member.userId !== access.userId && access.manageableRoles.includes(member.role) &&
          <button className="secondary" type="button" disabled={busy} onClick={() => setSelected(member)}>Revoke membership</button>}
      </li>)}
    </ul> : <p>No memberships yet.</p>)}
    {!page && !error && <p role="status">Loading memberships…</p>}
    {page?.nextCursor != null && <button className="secondary" type="button" disabled={busy} onClick={() => void run(async () => {
      const more = await get<MembershipPage>(path + '?after=' + page.nextCursor)
      setPage({ ...more, items: [...page.items, ...more.items] })
    })}>Load more members</button>}
    {selected && <form key={selected.userId + selected.role} onSubmit={event => {
      event.preventDefault()
      const reason = new FormData(event.currentTarget).get('reason')
      void run(async () => {
        await post(`${path}/${selected.userId}/${selected.role}/revoke`, { reason })
        setPage(await get<MembershipPage>(path))
        setSelected(undefined)
        setStatus('Membership revoked.')
      })
    }}>
      <h2>Revoke {title(selected.role)} membership</h2><p>{selected.userId}</p>
      <label className="field">Revocation reason<select name="reason" required defaultValue="">
        <option value="" disabled>Select a reason</option><option value="access_revoked">Access revoked</option>
        <option value="officer_turnover">Officer turnover</option><option value="role_change">Role change</option>
      </select></label>
      <div className="actions"><button type="submit" disabled={busy}>Confirm revocation</button>
        <button className="secondary" type="button" disabled={busy} onClick={() => setSelected(undefined)}>Cancel</button></div>
    </form>}
    {error && <p className="message error" role="alert">{error}</p>}
    {status && <p className="message" role="status">{status}</p>}
  </>
}
