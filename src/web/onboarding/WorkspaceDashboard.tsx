import { useEffect, useState } from 'react'
import { get } from './api'
import { FinanceMetrics, CollectionsChart } from './FinanceMetrics'
import type { Finance } from './FinanceMetrics'
import type { WorkspaceAccess, WorkspacePanel } from './OfficerWorkspace'
import { complianceDate, complianceStatus } from './ComplianceCalendar'
import type { ComplianceItem } from './ComplianceCalendar'

type Page<T> = { items: T[]; nextCursor: number | null }
type Handover = { id: string; status: string; plan: { role: string; effectiveAt: string } }

function useDashboardPage<T>(path: string | undefined) {
  const [result, setResult] = useState<{ page?: Page<T>; failed?: boolean }>({})

  useEffect(() => {
    if (!path) return
    let active = true
    void get<Page<T>>(path).then(page => {
      if (active) setResult({ page })
    }).catch(() => {
      if (active) setResult({ failed: true })
    })
    return () => { active = false }
  }, [path])

  return result
}

const handoverDate = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' })

export function WorkspaceDashboard({ tenant, access, open }: {
  tenant: string; access: WorkspaceAccess; open: (panel: WorkspacePanel) => void
}) {
  const base = '/associations/' + tenant
  const settings = useDashboardPage<unknown>(access.canReadSettings ? base + '/settings/history?pendingOnly=true' : undefined)
  const turnovers = useDashboardPage<Handover>(access.canManageTurnover ? base + '/officer-turnovers' : undefined)
  const compliance = useDashboardPage<ComplianceItem>(access.canReadCompliance ? base + '/compliance?remindersOnly=true' : undefined)
  const showFinance = access.canReadFinanceDashboard
  const [finance, setFinance] = useState<Finance>()
  const [financeFailed, setFinanceFailed] = useState(false)
  useEffect(() => {
    if (!showFinance) return
    let active = true
    void get<Finance>(base + '/finance-dashboard').then(result => { if (active) setFinance(result) })
      .catch(() => { if (active) setFinanceFailed(true) })
    return () => { active = false }
  }, [base, showFinance])
  const pending = settings.page?.items.length
  const handovers = turnovers.page?.items
    .filter(item => item.status === 'scheduled' && Date.parse(item.plan.effectiveAt) > Date.now())
    .sort((first, second) => Date.parse(first.plan.effectiveAt) - Date.parse(second.plan.effectiveAt))
    .slice(0, 3)

  return <>
    <div className="office-heading"><h1>Association dashboard</h1><p>{access.name}</p>
      {access.canPostOfficePayments && <div className="actions">
        <button className="secondary" type="button" onClick={() => open('collections')}>Verify deposits</button>
        <button type="button" onClick={() => open('collections')}>Record a payment</button>
      </div>}
    </div>
    {showFinance && <FinanceMetrics finance={finance} failed={financeFailed} />}
    <div className="dashboard-panels">
      {showFinance && <section className="office-card">
        <h2>Collections, last 12 months</h2>
        {finance ? <CollectionsChart months={finance.collections} />
          : <p className="dashboard-empty dashboard-chart-empty" role="status">{financeFailed
            ? 'Could not load monthly collections.' : 'Loading monthly collections…'}</p>}
      </section>}
      {(access.canReadSettings || access.canPostOfficePayments) && <section className="office-card">
        <h2>Needs your attention</h2>
        {access.canPostOfficePayments && <div className="dashboard-row">
          <p>{finance ? `${finance.pendingDeposits} awaiting deposit review`
            : financeFailed ? 'Could not load pending deposits.' : 'Loading pending deposits…'}</p>
          <button className="secondary" type="button" onClick={() => open('collections')}>View deposits</button>
        </div>}
        {access.canReadSettings && <div className="dashboard-row">
          <p aria-live="polite">{settings.failed ? 'Could not load pending setting changes.' : pending === undefined
            ? 'Loading pending setting changes…' : pending === 0 ? 'No setting changes awaiting approval.'
              : `${pending}${settings.page?.nextCursor != null ? '+' : ''} ${pending === 1 ? 'setting change' : 'setting changes'} awaiting approval.`}</p>
          <button className="secondary" type="button" onClick={() => open(access.canApproveSettings ? 'approvals' : 'settings')}>View pending changes</button>
        </div>}
      </section>}
      {showFinance && <section className="office-card">
        <h2>Fund balances</h2>
        <p className="dashboard-empty">Balances will appear after fund accounting is available.</p>
      </section>}
      {(access.canManageTurnover || access.canReadCompliance) && <section className="office-card">
        <h2>Coming up</h2>
        {handovers?.map(item => <div className="dashboard-row" key={item.id}>
          <strong>{item.plan.role.replace(/([a-z])([A-Z])/g, '$1 $2')} handover</strong>
          <time dateTime={item.plan.effectiveAt}>{handoverDate.format(new Date(item.plan.effectiveAt))}</time>
        </div>)}
        {access.canManageTurnover && <div className="dashboard-row">
          <p aria-live="polite">{turnovers.failed ? 'Could not load officer handovers.' : !handovers
            ? 'Loading officer handovers…' : handovers.length > 0 ? 'Scheduled officer handovers'
              : turnovers.page?.nextCursor != null ? 'View all handovers to check upcoming dates.' : 'No upcoming officer handovers.'}</p>
          <button className="secondary" type="button" onClick={() => open('turnover')}>View handover schedule</button>
        </div>}
        {compliance.page?.items.map(item => <div className="dashboard-row" key={item.id}>
          <div><strong>{item.title}</strong><small>{item.responsible}</small></div>
          <div><time dateTime={item.dueOn}>{complianceDate(item.dueOn)}</time>
            <small className="compliance-status" data-status={item.status}>{complianceStatus[item.status]}</small></div>
        </div>)}
        {access.canReadCompliance && <div className="dashboard-row">
          <p aria-live="polite">{compliance.failed ? 'Could not load compliance reminders.' : !compliance.page
            ? 'Loading compliance reminders…' : compliance.page.items.length === 0
              ? 'No compliance deadlines within their reminder window.' : 'Compliance reminders'}</p>
          <button className="secondary" type="button" onClick={() => open('compliance')}>View compliance calendar</button>
        </div>}
      </section>}
      {!showFinance && !access.canReadSettings && !access.canManageTurnover && !access.canReadCompliance &&
        <p className="office-card">Use the workspace menu to open the tools available to your role.</p>}
    </div>
  </>
}
