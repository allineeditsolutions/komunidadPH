import { formatCentavos } from './money'

type Month = { month: string; amountCentavos: number }
export type Finance = { asOf: string; collections: Month[]; assessedUnits: number; fullyPaidUnits: number;
  receivableCentavos: number; delinquentUnits: number; pendingDeposits: number }

const shortMonth = new Intl.DateTimeFormat('en-PH', { month: 'short', timeZone: 'UTC' })
const fullMonth = new Intl.DateTimeFormat('en-PH', { month: 'long', year: 'numeric', timeZone: 'UTC' })

export function FinanceMetrics({ finance, failed }: { finance?: Finance; failed: boolean }) {
  const current = finance?.collections.at(-1)
  const prior = finance?.collections.at(-2)
  const metrics = [
    ['Collected this month', current && formatCentavos(current.amountCentavos), prior && `Previous month ${formatCentavos(prior.amountCentavos)}`],
    ['Units fully paid', finance?.assessedUnits ? `${Math.round(finance.fullyPaidUnits / finance.assessedUnits * 100)}%`
      : finance && 'No assessed units', finance?.assessedUnits ? `${finance.fullyPaidUnits} of ${finance.assessedUnits} assessed units` : undefined],
    ['Total receivables', finance && formatCentavos(finance.receivableCentavos), finance && `Positive unit balances as of ${finance.asOf}`],
    ['Delinquent units', finance?.delinquentUnits, finance && 'Two or more overdue dues periods outside current plans'],
  ] as const
  return <>
    {failed && <p className="message error" role="alert">Could not load finance totals.</p>}
    <div className="dashboard-metrics" aria-busy={!finance && !failed}>
      {metrics.map(([label, value, detail]) => <section className="office-card dashboard-metric" key={label}>
        <h2>{label}</h2><p>{value ?? (failed ? 'Unavailable' : '…')}</p>{detail && <small>{detail}</small>}
      </section>)}
    </div>
  </>
}

export function CollectionsChart({ months }: { months: Month[] }) {
  const max = Math.max(1, ...months.map(month => Math.abs(month.amountCentavos)))
  return <>
    <div className="dashboard-chart-scroll" aria-hidden="true">
      <ol className="dashboard-chart">
        {months.map(({ month, amountCentavos }) => <li key={month}>
          <div className="dashboard-chart-column">
            <div className="dashboard-chart-positive">{amountCentavos > 0 &&
              <i style={{ height: `${amountCentavos / max * 100}%` }} />}</div>
            <div className="dashboard-chart-negative">{amountCentavos < 0 &&
              <i style={{ height: `${-amountCentavos / max * 100}%` }} />}</div>
          </div>
          <span>{shortMonth.format(new Date(month))}</span>
        </li>)}
      </ol>
    </div>
    <p className="small">Net cash, checks, and verified deposits after payment reversals and corrections.</p>
    <details>
      <summary>View monthly totals</summary>
      <table className="unit-table">
        <thead><tr><th scope="col">Month</th><th scope="col">Net collections</th></tr></thead>
        <tbody>{months.map(({ month, amountCentavos }) => <tr key={month}>
          <th scope="row">{fullMonth.format(new Date(month))}</th><td>{formatCentavos(amountCentavos)}</td>
        </tr>)}</tbody>
      </table>
    </details>
  </>
}
