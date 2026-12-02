import { useEffect, useState } from 'react'
import { describe, get } from './api'
import { formatCentavos } from './money'
import { TransparencyDocuments } from './TransparencyDocuments'

export type TransparencySummary = { asOf: string; netCollectionsCentavos: number; approvedExpensesCentavos: number; receivablesCentavos: number;
  assessedUnits: number; fullyPaidUnits: number; expenses: { category: string; amountCentavos: number }[] }

const dateFormat = new Intl.DateTimeFormat('en-PH', { dateStyle: 'long', timeZone: 'UTC' })
const percent = new Intl.NumberFormat('en-PH', { style: 'percent', maximumFractionDigits: 1 })
const colors = ['#1e7a66', '#4f8fb8', '#e9a23b', '#8c6bb1', '#5aa469', '#c2603f', '#6b7683']

export function Transparency({ tenant, canPublish }: { tenant: string; canPublish: boolean }) {
  const [summary, setSummary] = useState<TransparencySummary>()
  const [error, setError] = useState('')
  useEffect(() => {
    let active = true
    setSummary(undefined)
    setError('')
    void get<TransparencySummary>('/associations/' + tenant + '/transparency/summary')
      .then(result => { if (active) setSummary(result) })
      .catch(cause => { if (active) setError(describe(cause)) })
    return () => { active = false }
  }, [tenant])

  const year = summary?.asOf.slice(0, 4)
  return <>
    <div className="office-heading"><h1>Transparency page</h1>
      <p>{summary ? 'Association totals through ' + dateFormat.format(new Date(summary.asOf + 'T00:00:00Z')) + ' (Philippine date).'
        : 'View association-wide collections, spending, and receivables.'}</p>
    </div>
    {error && <p className="message error" role="alert">{error}</p>}
    {!summary && !error && <p role="status">Loading association totals…</p>}
    {summary && <>
      <div className="dashboard-metrics transparency-metrics">
        <section className="office-card dashboard-metric"><h2>Net collections in {year}</h2>
          <p>{formatCentavos(summary.netCollectionsCentavos)}</p></section>
        <section className="office-card dashboard-metric"><h2>Approved spending in {year}</h2>
          <p>{formatCentavos(summary.approvedExpensesCentavos)}</p></section>
        <section className="office-card dashboard-metric"><h2>Total receivables</h2>
          <p>{formatCentavos(summary.receivablesCentavos)}</p></section>
      </div>
      <div className="dashboard-panels">
        <section className="office-card">
          <h2>Where the dues went</h2>
          <SpendingBreakdown summary={summary} />
        </section>
        <section className="office-card">
          <h2>Units fully paid</h2>
          {summary.assessedUnits === 0 ? <p className="dashboard-empty">No units have posted assessments.</p> : <>
            <p className="transparency-paid">{percent.format(summary.fullyPaidUnits / summary.assessedUnits)}</p>
            <p>{summary.fullyPaidUnits} of {summary.assessedUnits} assessed units have no outstanding balance.</p>
          </>}
        </section>
      </div>
    </>}
    <TransparencyDocuments tenant={tenant} canPublish={canPublish} />
  </>
}

export function SpendingBreakdown({ summary }: { summary: TransparencySummary }) {
  if (summary.expenses.length === 0 || summary.approvedExpensesCentavos <= 0) {
    return <p className="dashboard-empty">No approved expenses for {summary.asOf.slice(0, 4)}.</p>
  }
  return <>
    <div className="transparency-chart" aria-hidden="true">
      {summary.expenses.map((expense, index) => <span key={expense.category} style={{
        backgroundColor: colors[index % colors.length], flexGrow: expense.amountCentavos / summary.approvedExpensesCentavos,
      }} />)}
    </div>
    <ul className="transparency-expenses" role="list">
      {summary.expenses.map((expense, index) => <li key={expense.category}>
        <span><i aria-hidden="true" style={{ backgroundColor: colors[index % colors.length] }} />{expense.category}</span>
        <span>{formatCentavos(expense.amountCentavos)} <small>{percent.format(expense.amountCentavos / summary.approvedExpensesCentavos)}</small></span>
      </li>)}
    </ul>
  </>
}
