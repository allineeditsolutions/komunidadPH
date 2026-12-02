import { useEffect, useState } from 'react'
import { describe, get } from './api'
import { formatCentavos } from './money'

type DelinquencyReport = { asOf: string; graceDays: number; totalOverdueDuesCentavos: number;
  units: { unitCode: string; overduePeriods: number; overdueDuesCentavos: number; outstandingCentavos: number }[] }

const date = new Intl.DateTimeFormat('en-PH', { dateStyle: 'long', timeZone: 'UTC' })

export function FinanceDelinquency({ path }: { path: string }) {
  const [report, setReport] = useState<DelinquencyReport>()
  const [error, setError] = useState('')
  useEffect(() => {
    let mounted = true
    void get<DelinquencyReport>(path + '/delinquency')
      .then(result => { if (mounted) setReport(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [path])

  if (error) return <p className="message error" role="alert">{error}</p>
  if (!report) return <p role="status">Loading delinquency…</p>
  return <>
    <p>As of {date.format(new Date(report.asOf + 'T00:00:00Z'))} · {report.graceDays} {report.graceDays === 1 ? 'day' : 'days'} billing grace</p>
    <dl className="statement-summary">
      <div><dt>Delinquent units</dt><dd>{report.units.length}</dd></div>
      <div><dt>Overdue dues</dt><dd>{formatCentavos(report.totalOverdueDuesCentavos)}</dd></div>
    </dl>
    {report.units.length === 0 ? <p className="dashboard-empty">No units have unpaid dues in two or more periods beyond the grace window.</p> :
      <div className="audit-table-wrap" role="region" aria-label="Delinquent units" tabIndex={0}>
        <table className="statement-table">
          <thead><tr><th scope="col">Unit</th><th scope="col">Overdue periods</th>
            <th scope="col">Overdue dues</th><th scope="col">Outstanding balance</th></tr></thead>
          <tbody>{report.units.map(unit => <tr key={unit.unitCode}>
            <th scope="row">{unit.unitCode}</th><td>{unit.overduePeriods}</td>
            <td>{formatCentavos(unit.overdueDuesCentavos)}</td><td>{formatCentavos(unit.outstandingCentavos)}</td>
          </tr>)}</tbody>
        </table>
      </div>}
  </>
}
