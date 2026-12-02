import { useEffect, useState } from 'react'
import { describe, get } from './api'
import { formatCentavos } from './money'

type Estimate = { chargeId: string; dueOn: string; spaceCode: string | null; outstandingCentavos: number;
  planProtectedCentavos: number; disputePaused: boolean; estimatedCentavos: number }
type Preview = { asOf: string; monthlyPercent: number; graceDays: number; totalEstimatedCentavos: number; charges: Estimate[]; periodPosted: boolean }

export function PenaltyPreview({ unitPath, statementThrough }: { unitPath: string; statementThrough: string }) {
  const [open, setOpen] = useState(false)
  const [preview, setPreview] = useState<Preview>()
  const [error, setError] = useState('')
  const [revision, setRevision] = useState(0)

  useEffect(() => {
    if (!open) return
    let mounted = true
    setPreview(undefined)
    setError('')
    void get<Preview>(unitPath + '/penalty-preview').then(result => { if (mounted) setPreview(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [open, unitPath, statementThrough, revision])

  return <details className="penalty-preview" onToggle={event => setOpen(event.currentTarget.open)}>
    <summary>Late penalty estimate</summary>
    {open && <>
      {!preview && !error && <p role="status">Calculating estimate…</p>}
      {error && <p className="message error" role="alert">{error}</p>}
      {preview && (preview.periodPosted ? <p>This month’s assessment has been posted. Check the statement entries for your unit.</p> :
        preview.monthlyPercent === 0 ? <p>Late penalty estimates are off.</p> : <>
        <p><strong>{formatCentavos(preview.totalEstimatedCentavos)}</strong> estimated for one month as of {preview.asOf}
          {' · '}{preview.monthlyPercent}% monthly rate · {preview.graceDays}-day grace period</p>
        <p>Your statement balance reflects posted entries. This estimate is for review.</p>
        {preview.charges.length === 0 ? <p>No unpaid dues beyond the grace period.</p> :
          <div className="audit-table-wrap" role="region" aria-label="Late penalty breakdown" tabIndex={0}>
            <table className="statement-table">
              <thead><tr><th scope="col">Charge</th><th scope="col">Unpaid principal</th><th scope="col">Estimate</th></tr></thead>
              <tbody>{preview.charges.map(charge => <tr key={charge.chargeId}>
                <td>{charge.spaceCode ? `Dues · ${charge.spaceCode}` : 'Unit dues'}
                  <small>Due <time dateTime={charge.dueOn}>{charge.dueOn}</time></small></td>
                <td>{formatCentavos(charge.outstandingCentavos)}
                  {charge.planProtectedCentavos > 0 && <small>{formatCentavos(charge.planProtectedCentavos)} covered by plan</small>}</td>
                <td>{formatCentavos(charge.estimatedCentavos)}{charge.disputePaused && <small>Paused for dispute</small>}</td>
              </tr>)}</tbody>
            </table>
          </div>}
      </>)}
      {(preview || error) && <button className="secondary review-refresh" type="button"
        onClick={() => setRevision(value => value + 1)}>Refresh estimate</button>}
    </>}
  </details>
}
