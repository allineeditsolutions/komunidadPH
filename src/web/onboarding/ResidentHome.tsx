import { useEffect, useState } from 'react'
import { describe, get } from './api'
import type { AnnouncementFeed } from './Announcements'
import { formatCentavos } from './money'
import { SpendingBreakdown } from './Transparency'
import type { TransparencySummary } from './Transparency'
import type { StatementShortcut, StatementUnit } from './UnitStatement'
import { CheckoutReviewAction, SandboxPaymentAcknowledgment, sandboxStatus, type SandboxCheckout } from './CheckoutReview'

type UnitPage = { items: StatementUnit[]; nextCursor: number | null }
type Balance = { asOf: string; balanceCentavos: number; netDuesCentavos: number; netPenaltyCentavos: number;
  canSubmitBankDeposit: boolean; openDisputes: number; leaseStartsOn: string | null }
const dueDate = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeZone: 'UTC' })
const uuid = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i

export function readCheckoutReturn() {
  const query = new URLSearchParams(location.search)
  const tenant = query.get('association') ?? ''
  const unit = query.get('sandboxUnit') ?? ''
  const attempt = query.get('sandboxAttempt') ?? ''
  return uuid.test(tenant) && uuid.test(unit) && uuid.test(attempt) ? { tenant, unit, attempt } : undefined
}

function useHomeResource<T>(path: string) {
  const [result, setResult] = useState<{ data?: T; error?: string }>()
  const [attempt, setAttempt] = useState(0)
  useEffect(() => {
    let current = true
    void get<T>(path).then(data => { if (current) setResult({ data }) })
      .catch(cause => { if (current) setResult({ error: describe(cause) }) })
    return () => { current = false }
  }, [path, attempt])
  function retry() {
    setResult(undefined)
    setAttempt(value => value + 1)
  }
  return { ...result, retry }
}

function HomeError({ error, action, retry }: { error: string; action: string; retry: () => void }) {
  return <div className="resident-home-error"><p className="message error" role="alert">{error}</p>
    <button type="button" className="secondary" onClick={retry}>{action}</button></div>
}

export function ResidentHome({ tenant, association, onStatement, onTransparency, onAnnouncements }: {
  tenant: string; association: string; onStatement: (shortcut: StatementShortcut) => void
  onTransparency?: () => void; onAnnouncements?: () => void
}) {
  const base = '/associations/' + tenant
  const checkout = readCheckoutReturn()
  const checkoutPath = checkout?.tenant === tenant
    ? base + '/units/' + checkout.unit + '/checkout/sandbox/' + checkout.attempt : undefined
  return <>
    <div className="office-heading"><h1>Resident home</h1><p>{association}</p></div>
    {checkoutPath && <CheckoutReturn key={checkoutPath} path={checkoutPath} />}
    <div className="resident-home">
      <ResidentBalance base={base} onStatement={onStatement} />
      {(onTransparency || onAnnouncements) && <div className="dashboard-panels resident-home-community">
        {onTransparency && <HomeTransparency path={base + '/transparency/summary'} onOpen={onTransparency} />}
        {onAnnouncements && <HomeAnnouncements path={base + '/announcements'} onOpen={onAnnouncements} />}
      </div>}
    </div>
  </>
}

function CheckoutReturn({ path }: { path: string }) {
  const result = useHomeResource<SandboxCheckout>(path)
  const [dismissed, setDismissed] = useState(false)
  if (dismissed) return null
  return <section className="office-card" aria-label="PayMongo sandbox return">
    <h2>PayMongo sandbox return</h2>
    {result.error ? <HomeError error={result.error} action="Retry checkout status" retry={result.retry} /> : <>
      <p role="status">{result.data ? sandboxStatus(result.data.status) : 'Checking test checkout…'}</p>
      {result.data?.acknowledgment && <SandboxPaymentAcknowledgment acknowledgment={result.data.acknowledgment} />}
      {result.data && result.data.status !== 'Verified' &&
        <button type="button" className="secondary" onClick={result.retry}>Refresh checkout status</button>}
    </>}
    <button type="button" className="secondary" onClick={() => {
      const url = new URL(location.href)
      url.searchParams.delete('sandboxUnit')
      url.searchParams.delete('sandboxAttempt')
      history.replaceState(history.state, '', url)
      setDismissed(true)
    }}>Dismiss checkout status</button>
  </section>
}

function ResidentBalance({ base, onStatement }: { base: string; onStatement: (shortcut: StatementShortcut) => void }) {
  const path = base + '/units/resident-home'
  const directory = useHomeResource<UnitPage>(path)
  const [additional, setAdditional] = useState<UnitPage>()
  const [unitId, setUnitId] = useState('')
  const [paging, setPaging] = useState(false)
  const [pageError, setPageError] = useState('')
  const units = [...(directory.data?.items ?? []), ...(additional?.items ?? [])]
  const unit = units.find(row => row.id === unitId) ?? units[0]
  const cursor = (additional ?? directory.data)?.nextCursor

  async function loadMore() {
    if (cursor == null || paging) return
    setPaging(true)
    setPageError('')
    try {
      const page = await get<UnitPage>(path + '?after=' + cursor)
      setAdditional({ ...page, items: [...(additional?.items ?? []), ...page.items] })
    } catch (cause) { setPageError(describe(cause)) } finally { setPaging(false) }
  }

  return <section className="office-card resident-home-balance" aria-labelledby="resident-home-amount">
    <h2 id="resident-home-amount">Amount due</h2>
    {(units.length > 1 || cursor != null) && <div className="resident-home-units">
      <div className="field">
        <label htmlFor="home-balance-unit">Unit for balance</label>
        <select id="home-balance-unit" value={unit?.id ?? ''} onChange={event => setUnitId(event.target.value)}>
          {units.map(row => <option value={row.id} key={row.id}>{row.code}</option>)}
        </select>
      </div>
      {cursor != null && <button className="secondary" type="button" disabled={paging} onClick={() => void loadMore()}>Load more units</button>}
    </div>}
    {pageError && <p role="alert" className="message error">{pageError}</p>}
    {directory.error ? <HomeError error={directory.error} action="Retry units" retry={directory.retry} />
      : !directory.data ? <p role="status">Loading your units…</p>
        : unit ? <HomeAmount key={unit.id} unitPath={base + '/units/' + unit.id} unit={unit} onStatement={onStatement} />
          : <p className="dashboard-empty">No units are available for statements.</p>}
  </section>
}

function HomeAmount({ unitPath, unit, onStatement }: { unitPath: string; unit: StatementUnit; onStatement: (shortcut: StatementShortcut) => void }) {
  const { data, error, retry } = useHomeResource<Balance>(unitPath + '/resident-home')
  if (error) return <HomeError error={error} action="Retry balance" retry={retry} />
  if (!data) return <p role="status">Loading balance…</p>
  return <>
    <p className="resident-home-amount">{formatCentavos(Math.max(0, data.balanceCentavos))}</p>
    <p className="resident-home-amount-date">{data.leaseStartsOn ? 'Lease balance' : 'Unit ' + unit.code} as of{' '}
      <time dateTime={data.asOf}>{dueDate.format(new Date(data.asOf + 'T00:00:00Z'))}</time></p>
    {data.balanceCentavos < 0 ? <p>Credit balance of {formatCentavos(-data.balanceCentavos)}</p>
      : data.balanceCentavos === 0 && <p>No outstanding balance.</p>}
    {(data.netDuesCentavos !== 0 || data.netPenaltyCentavos !== 0) && <dl className="resident-home-charge-summary">
      <div><dt>Posted dues</dt><dd>{formatCentavos(data.netDuesCentavos)}</dd></div>
      {data.netPenaltyCentavos !== 0 && <div><dt>Net late penalties</dt><dd>{formatCentavos(data.netPenaltyCentavos)}</dd></div>}
    </dl>}
    {data.openDisputes > 0 && <div className="resident-home-disputes">
      <strong>{data.openDisputes === 1 ? '1 open charge dispute' : data.openDisputes + ' open charge disputes'}</strong>
      <p>Awaiting a board decision. See your statement for charge details.</p>
    </div>}
    <div className="actions">
      <button type="button" onClick={() => onStatement({ unit })}>View statement</button>
      {data.balanceCentavos > 0 && data.canSubmitBankDeposit && <CheckoutReviewAction unitPath={unitPath} />}
      {data.balanceCentavos > 0 && data.canSubmitBankDeposit && <button type="button" className="secondary"
        onClick={() => onStatement({ unit, uploadDeposit: true })}>Upload deposit slip</button>}
    </div>
  </>
}

function HomeTransparency({ path, onOpen }: { path: string; onOpen: () => void }) {
  const { data, error, retry } = useHomeResource<TransparencySummary>(path)
  return <section className="office-card" aria-labelledby="resident-home-spending">
    <h2 id="resident-home-spending">Where the dues went{data ? ' in ' + data.asOf.slice(0, 4) : ''}</h2>
    {error ? <HomeError error={error} action="Retry spending summary" retry={retry} />
      : data ? <SpendingBreakdown summary={data} /> : <p role="status">Loading spending summary…</p>}
    <button type="button" className="secondary" onClick={onOpen}>View transparency page</button>
  </section>
}

function HomeAnnouncements({ path, onOpen }: { path: string; onOpen: () => void }) {
  const { data, error, retry } = useHomeResource<AnnouncementFeed>(path)
  return <section className="office-card" aria-labelledby="resident-home-notices">
    <h2 id="resident-home-notices">Recent announcements</h2>
    {error ? <HomeError error={error} action="Retry announcements" retry={retry} />
      : !data ? <p role="status">Loading announcements…</p>
        : data.items.length === 0 ? <p className="dashboard-empty">No announcements have been published yet.</p>
          : data.items.slice(0, 3).map(item => <article className="resident-home-notice" key={item.id}>
            <h3>{item.title} {item.emergency && <span className="announcement-emergency">Emergency</span>}</h3>
            <p className="announcement-body">{item.body.length > 200 ? item.body.slice(0, 200).trimEnd() + '…' : item.body}</p>
          </article>)}
    <button type="button" className="secondary" onClick={onOpen}>View all announcements</button>
  </section>
}
