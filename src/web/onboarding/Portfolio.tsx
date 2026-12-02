import { useEffect, useState } from 'react'
import { ApiError, describe, get, portfolioPath } from './api'
import { complianceDate } from './ComplianceCalendar'
import { formatCentavos } from './money'
import type { WorkspacePanel } from './OfficerWorkspace'

type Metrics = { units: number; assessedUnits: number; fullyPaidUnits: number; monthlyCollectionsCentavos: number;
  receivableCentavos: number; openRequests: number; nextDeadline: { title: string; dueOn: string } | null }
type PortfolioAssociation = { tenantId: string; name: string; associationType: string; metrics: Metrics | null }
export type PropertyPortfolio = { asOf: string; associations: PortfolioAssociation[] }

const number = new Intl.NumberFormat('en-PH')
const rate = (metrics: Metrics) => metrics.assessedUnits ? Math.round(100 * metrics.fullyPaidUnits / metrics.assessedUnits) : null

export default function Portfolio({ initial, onOpen }: {
  initial?: PropertyPortfolio
  onOpen: (tenant: string, panel: WorkspacePanel) => Promise<void>
}) {
  const [summary, setSummary] = useState(initial)
  const [loading, setLoading] = useState(!initial)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    if (initial) return
    let mounted = true
    void get<PropertyPortfolio>(portfolioPath).then(result => { if (mounted) setSummary(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
      .finally(() => { if (mounted) setLoading(false) })
    return () => { mounted = false }
  }, [initial])

  async function refresh() {
    try { setSummary(await get<PropertyPortfolio>(portfolioPath)) }
    catch (cause) {
      setSummary(undefined)
      throw cause
    }
  }

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  function open(tenantId: string, panel: WorkspacePanel) {
    void run(async () => {
      try { await onOpen(tenantId, panel) }
      catch (cause) {
        if (cause instanceof ApiError && cause.status === 403) await refresh().catch(() => undefined)
        throw cause
      }
    })
  }

  const rows = summary?.associations ?? []
  const visible = rows.flatMap(row => row.metrics ? [row.metrics] : [])
  const rates = visible.map(rate).filter(value => value !== null)
  const units = visible.reduce((total, metrics) => total + metrics.units, 0)
  const requests = visible.reduce((total, metrics) => total + metrics.openRequests, 0)
  const kpis = [
    ['Associations', number.format(rows.length)],
    ['Units managed', visible.length ? number.format(units) : '—'],
    ['Average collection rate', rates.length ? Math.round(rates.reduce((total, value) => total + value, 0) / rates.length) + '%' : '—'],
    ['Open maintenance requests', visible.length ? number.format(requests) : '—'],
  ]

  return <>
    <div className="office-heading portfolio-heading"><h1>Portfolio</h1>
      <p>Review collections and open work across the associations you manage.</p>
      <button type="button" className="secondary" disabled={busy || loading} onClick={() => void run(refresh)}>Refresh portfolio</button>
    </div>
    {loading && <p role="status">Loading portfolio…</p>}
    {error && <p className="message error" role="alert">{error}</p>}
    {summary && <>
      <div className="dashboard-metrics">
        {kpis.map(([label, value]) => <section className="office-card dashboard-metric" key={label}>
          <h2>{label}</h2><p>{value}</p>
        </section>)}
      </div>
      {visible.length < rows.length && <p className="message" role="status">
        Summaries are available for {visible.length} of {rows.length} managed associations. Review the privacy notice for each remaining association.
      </p>}
      <section className="office-card portfolio-table-card" aria-label="Managed associations">
        <div className="portfolio-table-heading"><h2>Managed associations</h2>
          <p>As of <time dateTime={summary.asOf}>{complianceDate(summary.asOf)}</time></p></div>
        {!rows.length ? <p className="dashboard-empty">No managed associations.</p> :
          <div className="audit-table-wrap" role="region" aria-label="Association summaries" tabIndex={0}>
            <table className="audit-table portfolio-table" role="table">
              <thead><tr>{['Association', 'Type', 'Units', 'Collection rate', 'Collected this month', 'Receivables',
                'Open requests', 'Next deadline', 'Workspace'].map(label => <th scope="col" key={label}>{label}</th>)}</tr></thead>
              <tbody role="rowgroup">{rows.map(row => {
                const metrics = row.metrics
                const percentage = metrics && rate(metrics)
                return <tr key={row.tenantId} role="row">
                  <th scope="row" role="rowheader">{row.name}</th>
                  <td data-label="Type" role="cell">{row.associationType === 'Hoa' ? 'HOA' : 'Condominium'}</td>
                  {metrics ? <>
                    <td data-label="Units" role="cell">{number.format(metrics.units)}</td>
                    <td data-label="Collection rate" role="cell">{percentage === null ? 'No assessed units' : <span className="portfolio-rate">
                      <meter min={0} max={100} value={percentage} aria-hidden="true" />
                      <span>{percentage}%</span>
                    </span>}</td>
                    <td data-label="Collected this month" role="cell">{formatCentavos(metrics.monthlyCollectionsCentavos)}</td>
                    <td data-label="Receivables" role="cell">{formatCentavos(metrics.receivableCentavos)}</td>
                    <td data-label="Open requests" role="cell">{metrics.openRequests === 0 ? '0' :
                      <button type="button" className="secondary portfolio-link" disabled={busy}
                        aria-label={'Open maintenance for ' + row.name} onClick={() => open(row.tenantId, 'maintenance')}>
                        {number.format(metrics.openRequests)}</button>}</td>
                    <td data-label="Next deadline" role="cell">{metrics.nextDeadline ? <>
                      <span>{metrics.nextDeadline.title}</span><small>
                        <time dateTime={metrics.nextDeadline.dueOn}>{complianceDate(metrics.nextDeadline.dueOn)}</time></small>
                    </> : 'None scheduled'}</td>
                  </> : <td colSpan={6} role="cell">Privacy acknowledgment required</td>}
                  <td role="cell"><button type="button" className="secondary portfolio-link" disabled={busy}
                    aria-label={(metrics ? 'Open ' : 'Review privacy notice for ') + row.name} onClick={() => open(row.tenantId, 'overview')}>
                    {metrics ? 'Open' : 'Review notice'}</button></td>
                </tr>
              })}</tbody>
            </table>
          </div>}
        {visible.length > 0 && <p className="small portfolio-note">Collection rates are based on fully paid assessed units. The average gives equal weight to each association with assessed units.</p>}
      </section>
    </>}
  </>
}
