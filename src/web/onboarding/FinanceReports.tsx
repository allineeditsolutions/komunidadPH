import { useEffect, useRef, useState } from 'react'
import { describe, downloadReport, get } from './api'
import { formatCentavos } from './money'
import { FinanceExceptions } from './FinanceExceptions'
import { FinanceDelinquency } from './FinanceDelinquency'
import { FinanceGoodStanding } from './FinanceGoodStanding'
import { FinanceBoardPack } from './FinanceBoardPack'
import { FinanceMemberRoster } from './FinanceMemberRoster'
import { AnnualReconciliation } from './AnnualReconciliation'

type Month = { month: string; grossCollectionsCentavos: number; collectionAdjustmentsCentavos: number;
  netCollectionsCentavos: number; approvedExpensesCentavos: number }
type Expense = { fund: string; category: string; amountCentavos: number }
type Activity = { year: number; through: string; netCollectionsCentavos: number; approvedExpensesCentavos: number; isClosedYear: boolean;
  months: Month[]; expenses: Expense[] }
const monthName = new Intl.DateTimeFormat('en-PH', { month: 'long', timeZone: 'UTC' })

const reportCards = [
  { id: 'annual', title: 'Annual financial activity', description: 'Collections and approved expenses by month and purpose.', action: 'View annual activity' },
  { id: 'delinquency', title: 'Delinquency report', description: 'Units with unpaid dues in two or more periods beyond the grace window. Board access only.', action: 'Open delinquency report', boardOnly: true },
  { id: 'exceptions', title: 'Exceptions report', description: 'Waivers, reversals, rejected deposits, and settings decisions.', action: 'Open exceptions report' },
  { id: 'standing', title: 'Members in good standing', description: 'Review which units are in good financial standing. Board access only.', action: 'Open good-standing report', boardOnly: true },
  { id: 'board', title: 'Monthly board pack', description: 'Financial summary, budget vs actual, collections, and open items in one PDF.', action: 'Open board pack' },
  { id: 'members', title: 'Member list for DHSUD', description: 'Download the draft HOA roster and record the signed master list.', action: 'Open member list', boardOnly: true },
] as const

export function FinanceReports({ tenant, canReadUnitStanding, associationType, canReconcile, userId }: {
  tenant: string; canReadUnitStanding: boolean; associationType: string; canReconcile: boolean; userId: string
}) {
  const path = '/associations/' + tenant + '/finance-reports'
  const [selected, setSelected] = useState<(typeof reportCards)[number]>()
  const dialog = useRef<HTMLDialogElement>(null)
  useEffect(() => {
    if (selected) dialog.current?.showModal()
  }, [selected])

  return <>
    <div className="office-heading"><h1>Reports</h1><p>Review association finances and prepare reports for the board.</p></div>
    <div className="report-grid">
      {reportCards.filter(card => (!('boardOnly' in card) || canReadUnitStanding) &&
        (card.id !== 'members' || associationType === 'Hoa')).map(card =>
        <section key={card.id} className="office-card report-card">
          <h2>{card.title}</h2>
          <p>{card.description}</p>
          <button type="button" className={card.id === 'annual' ? '' : 'secondary'}
            onClick={() => setSelected(card)}>{card.action}</button>
        </section>)}
    </div>
    <dialog ref={dialog} className="payment-dialog report-dialog" aria-labelledby="report-dialog-title"
      onClose={() => setSelected(undefined)}>
      {selected && <>
        <div className="unit-drawer-head">
          <h2 id="report-dialog-title">{selected.title}</h2>
          <form method="dialog"><button type="submit" className="secondary">Close</button></form>
        </div>
        {selected.id === 'annual' && <AnnualFinanceActivity path={path} canSubmit={canReconcile} canDecide={canReadUnitStanding} userId={userId} />}
        {selected.id === 'delinquency' && <FinanceDelinquency path={path} />}
        {selected.id === 'standing' && <FinanceGoodStanding path={path} />}
        {selected.id === 'exceptions' && <FinanceExceptions path={path} />}
        {selected.id === 'board' && <FinanceBoardPack path={path} />}
        {selected.id === 'members' && <FinanceMemberRoster path={path} />}
      </>}
    </dialog>
  </>
}

function AnnualFinanceActivity({ path, canSubmit, canDecide, userId }: {
  path: string; canSubmit: boolean; canDecide: boolean; userId: string
}) {
  const [year, setYear] = useState<number>()
  const [report, setReport] = useState<Activity>()
  const [loading, setLoading] = useState(true)
  const [downloading, setDownloading] = useState(false)
  const [error, setError] = useState('')
  const query = year ? '?year=' + year : ''

  useEffect(() => {
    let mounted = true
    setReport(undefined)
    setError('')
    setLoading(true)
    void get<Activity>(path + '/annual' + query).then(value => { if (mounted) setReport(value) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
      .finally(() => { if (mounted) setLoading(false) })
    return () => { mounted = false }
  }, [path, query])

  return <>
    <section>
      <form className="opening-upload" key={report?.year ?? year ?? 'current'} onSubmit={event => {
        event.preventDefault()
        setYear(Number(new FormData(event.currentTarget).get('year')))
      }}>
        <label className="field">Calendar year<input name="year" type="number" min={2000} step={1} required
          defaultValue={report?.year ?? year} disabled={downloading} /></label>
        <button type="submit" disabled={downloading}>View year</button>
      </form>
      {loading && <p role="status">Loading financial activity…</p>}
      {error && <p className="message error" role="alert">{error}</p>}
      {report && <>
        <div className="actions review-refresh">
          <p>Activity through {report.through}</p>
          <button type="button" className="secondary" disabled={downloading} onClick={async () => {
            setError('')
            setDownloading(true)
            try {
              await downloadReport(path + '/collections.csv?year=' + report.year, `collections-${report.year}.csv`)
            } catch (cause) { setError(describe(cause)) } finally { setDownloading(false) }
          }}>Export collections CSV</button>
        </div>
        <dl className="statement-summary">
          <div><dt>Net collections</dt><dd>{formatCentavos(report.netCollectionsCentavos)}</dd></div>
          <div><dt>Approved spending</dt><dd>{formatCentavos(report.approvedExpensesCentavos)}</dd></div>
        </dl>
        <div className="audit-table-wrap" role="region" aria-label="Monthly collections and expenses" tabIndex={0}>
          <table className="statement-table">
            <thead><tr><th scope="col">Month</th><th scope="col">Gross collections</th><th scope="col">Adjustments</th>
              <th scope="col">Net collections</th><th scope="col">Approved spending</th></tr></thead>
            <tbody>{report.months.map(row => <tr key={row.month}>
              <th scope="row">{monthName.format(new Date(row.month + 'T00:00:00Z'))}</th>
              <td>{formatCentavos(row.grossCollectionsCentavos)}</td><td>{formatCentavos(row.collectionAdjustmentsCentavos)}</td>
              <td>{formatCentavos(row.netCollectionsCentavos)}</td><td>{formatCentavos(row.approvedExpensesCentavos)}</td>
            </tr>)}</tbody>
          </table>
        </div>
      </>}
    </section>
    {report && <section className="review-panel" aria-label="Approved expenses by purpose">
      <h3>Approved expenses by purpose</h3>
      {report.expenses.length === 0 ? <p>No approved expenses for {report.year}.</p> :
        <div className="audit-table-wrap" role="region" aria-label="Expense categories and funds" tabIndex={0}>
          <table className="statement-table">
            <thead><tr><th scope="col">Category</th><th scope="col">Fund</th><th scope="col">Amount</th></tr></thead>
            <tbody>{report.expenses.map(row => <tr key={row.fund + row.category}>
              <td>{row.category}</td><td>{row.fund}</td><td>{formatCentavos(row.amountCentavos)}</td>
            </tr>)}</tbody>
          </table>
        </div>}
    </section>}
    {report?.isClosedYear && <AnnualReconciliation key={report.year} path={path + '/annual/' + report.year + '/reconciliation'}
      canSubmit={canSubmit} canDecide={canDecide} userId={userId} />}
  </>
}
