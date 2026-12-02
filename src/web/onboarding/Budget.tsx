import { useEffect, useRef, useState } from 'react'
import { ApiError, describe, get, post, postFile } from './api'
import { formatCentavos, parseCentavos } from './money'

type Line = { fund: string; category: string; amountCentavos: number }
type Revision = { id: string; lines: Line[]; decidedAt: string | null; canDecide: boolean; declineReason: string | null }
type Report = { year: number; asOf: string; approved: Revision | null; pending: Revision | null;
  latestDecline: Revision | null; actuals: Line[]; categories: string[]; funds: string[] }
type Action = { kind: 'propose'; requestId: string } | { kind: 'approve' | 'decline'; id: string }
const dateFormat = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeZone: 'Asia/Manila' })

export function Budget({ tenant, canPropose }: { tenant: string; canPropose: boolean }) {
  const path = '/associations/' + tenant + '/budgets'
  const [year, setYear] = useState<number>()
  const [fund, setFund] = useState('')
  const [report, setReport] = useState<Report>()
  const [action, setAction] = useState<Action>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')
  const dialog = useRef<HTMLDialogElement>(null)
  const reportPath = path + (year ? '?year=' + year : '')
  const title = action?.kind === 'approve' ? 'Approve annual budget' : action?.kind === 'decline' ? 'Decline annual budget' : 'Propose annual budget'

  useEffect(() => {
    let mounted = true
    setReport(undefined)
    setError('')
    void get<Report>(reportPath).then(result => { if (mounted) setReport(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [reportPath])
  useEffect(() => {
    const element = dialog.current
    if (action) element?.showModal()
    return () => element?.close()
  }, [action])

  function open(next?: Action) {
    setError('')
    setStatus('')
    setAction(next)
  }

  function amounts(lines: Line[], category: string) {
    return lines.filter(line => line.category === category && (!fund || line.fund === fund))
      .reduce((sum, line) => sum + line.amountCentavos, 0)
  }
  const rows = report?.categories.map(category => ({
    category, budget: amounts(report.approved?.lines ?? [], category), actual: amounts(report.actuals, category),
  })) ?? []
  const budgetTotal = rows.reduce((sum, row) => sum + row.budget, 0)
  const actualTotal = rows.reduce((sum, row) => sum + row.actual, 0)

  return <>
    <div className="office-heading"><h1>Budget vs actual</h1><p>Compare approved expenses with the annual budget.</p></div>
    <section className="office-card review-panel" aria-label="Budget comparison">
      <form className="opening-upload" key={report?.year ?? year ?? 'current'} onSubmit={event => {
        event.preventDefault()
        setStatus('')
        setYear(Number(new FormData(event.currentTarget).get('year')))
      }}>
        <label className="field">Calendar year<input name="year" type="number" min={2000} max={2100} step={1}
          defaultValue={report?.year ?? year} required disabled={busy} /></label>
        <button type="submit" disabled={busy}>View year</button>
      </form>
      {!report && !error && <p role="status">Loading budget…</p>}
      {error && !action && <p className="message error" role="alert">{error}</p>}
      {status && <p className="message" role="status">{status}</p>}
      {report && <>
        <div className="actions review-refresh">
          <label htmlFor="budget-fund">Fund</label>
          <select value={fund} onChange={event => setFund(event.target.value)} id="budget-fund" className="budget-fund">
            <option value="">All funds</option>
            {report.funds.map(value => <option key={value}>{value}</option>)}
          </select>
          {canPropose && !report.pending && <button type="button" disabled={busy}
            onClick={() => open({ kind: 'propose', requestId: crypto.randomUUID() })}>
            {report.approved ? 'Propose revised budget' : 'Propose budget'}</button>}
        </div>
        {report.approved?.decidedAt ? <p>Approved {dateFormat.format(new Date(report.approved.decidedAt))}.{' '}
          <a href={'/api/v1' + path + '/' + report.approved.id + '/resolution'} download>Download board resolution</a>
        </p> : <p>No approved budget for {report.year}.</p>}
        <p>Approved expenses through {report.asOf}.</p>
        <dl className="statement-summary">
          <div><dt>Annual budget</dt><dd>{report.approved ? formatCentavos(budgetTotal) : '—'}</dd></div>
          <div><dt>Approved spending</dt><dd>{formatCentavos(actualTotal)}</dd></div>
          <div><dt>Variance</dt><dd>{report.approved ? formatCentavos(budgetTotal - actualTotal) : '—'}</dd></div>
        </dl>
        <div className="audit-table-wrap" role="region" aria-label="Budget and spending by category" tabIndex={0}>
          <table className="statement-table">
            <thead><tr><th scope="col">Category</th><th scope="col">Budget</th><th scope="col">Actual</th><th scope="col">Used</th><th scope="col">Variance</th></tr></thead>
            <tbody>{rows.map(row => <tr key={row.category}>
              <th scope="row">{row.category}</th><td>{report.approved ? formatCentavos(row.budget) : '—'}</td><td>{formatCentavos(row.actual)}</td>
              <td>{row.budget > 0 ? <>
                <progress value={Math.min(row.actual, row.budget)} max={row.budget} aria-label={row.category + ' budget used'} />
                <small>{Math.round(100 * row.actual / row.budget)}%</small>
              </> : row.actual > 0 && report.approved ? 'Unbudgeted' : '—'}</td>
              <td className={report.approved && row.budget < row.actual ? 'budget-over' : undefined}>
                {report.approved ? formatCentavos(row.budget - row.actual) : '—'}</td>
            </tr>)}</tbody>
          </table>
        </div>
      </>}
    </section>
    {report?.latestDecline && <p className="message" role="status">Latest proposal declined. {report.latestDecline.declineReason}</p>}
    {report?.pending && <section className="office-card review-panel" aria-label="Pending budget proposal">
      <h2>Pending budget proposal</h2>
      <p>{formatCentavos(report.pending.lines.reduce((sum, line) => sum + line.amountCentavos, 0))} proposed for {report.year}</p>
      <ul className="invites">{report.pending.lines.map(line =>
        <li key={line.fund + line.category}><span>{line.category} · {line.fund}</span><strong>{formatCentavos(line.amountCentavos)}</strong></li>)}</ul>
      {report.pending.canDecide && <div className="actions">
        <button type="button" onClick={() => open({ kind: 'approve', id: report.pending!.id })} disabled={busy}>Approve budget</button>
        <button type="button" className="secondary" onClick={() => open({ kind: 'decline', id: report.pending!.id })} disabled={busy}>Decline budget</button>
      </div>}
    </section>}
    {action && report && <dialog ref={dialog} className="payment-dialog" aria-label={title}
      onCancel={event => { event.preventDefault(); if (!busy) open() }}>
      <form onSubmit={async event => {
        event.preventDefault()
        const form = new FormData(event.currentTarget)
        setBusy(true)
        setError('')
        try {
          if (action.kind === 'propose') {
            const lines = report.funds.flatMap(value => report.categories.flatMap(category => {
              const amount = String(form.get(value + ':' + category) ?? '').trim()
              return amount ? [{ fund: value, category, amountCentavos: parseCentavos(amount) }] : []
            }))
            await post(path, { id: action.requestId, year: report.year, lines })
          } else if (action.kind === 'approve') {
            const file = form.get('resolution')
            if (!(file instanceof File) || !file.size) throw new ApiError(400, 'settings.resolution_invalid')
            if (file.size > 5 * 1024 * 1024) throw new ApiError(400, 'settings.resolution_too_large')
            await postFile(path + '/' + action.id + '/approve', file, 'application/pdf')
          } else {
            await post(path + '/' + action.id + '/decline', { reason: form.get('reason') })
          }
          setAction(undefined)
          setStatus(action.kind === 'propose' ? 'Budget proposed.' : action.kind === 'approve' ? 'Budget approved.' : 'Budget declined.')
          setReport(await get<Report>(reportPath))
        } catch (cause) {
          setError(describe(cause))
        } finally { setBusy(false) }
      }}>
        <h2>{title}</h2>
        <p>Calendar year {report.year}</p>
        {action.kind === 'propose' && <>
          <p>Enter amounts in pesos for the full annual budget.</p>
          {report.funds.map(value => <fieldset key={value} className="budget-amounts">
            <legend>{value}</legend>
            {report.categories.map(category => {
              const current = report.approved?.lines.find(line => line.fund === value && line.category === category)
              return <label className="field" key={category}>{category}
                <input name={value + ':' + category} inputMode="decimal" pattern="[0-9]+(\.[0-9]{1,2})?"
                  defaultValue={current ? (current.amountCentavos / 100).toFixed(2) : ''} disabled={busy} />
              </label>
            })}
          </fieldset>)}
        </>}
        {action.kind === 'approve' && <label className="field">Board resolution (PDF, up to 5 MB)
          <input type="file" name="resolution" accept="application/pdf" disabled={busy} required /></label>}
        {action.kind === 'decline' && <label className="field">Reason<textarea name="reason" maxLength={240} disabled={busy} required /></label>}
        {error && <p className="message error" role="alert">{error}</p>}
        <div className="actions">
          <button type="button" className="secondary" onClick={() => open()} disabled={busy}>Cancel</button>
          <button disabled={busy}>{action.kind === 'propose' ? 'Send to board' : 'Record decision'}</button>
        </div>
      </form>
    </dialog>}
  </>
}
