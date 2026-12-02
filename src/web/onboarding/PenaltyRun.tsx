import { useState } from 'react'
import { ApiError, describe, get, post } from './api'
import { formatCentavos } from './money'

type Line = { unitCode: string; chargeId: string; dueOn: string; spaceCode: string | null; principalCentavos: number; amountCentavos: number }
type Posted = { id: string; assessedOn: string; monthlyPercent: number; entryCount: number; totalCentavos: number }
type Review = { assessedOn: string; monthlyPercent: number; graceDays: number; totalCentavos: number | null;
  reviewHash: string | null; lines: Line[]; postedRun: Posted | null }

export function PenaltyRun({ billingPath }: { billingPath: string }) {
  const path = billingPath + '/penalties'
  const [review, setReview] = useState<Review>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    try {
      await action()
    } catch (cause) {
      setError(describe(cause))
      if (cause instanceof ApiError && (cause.code === 'penalty.review_changed' || cause.code === 'penalty.run_exists')) {
        setReview(undefined)
      }
    } finally {
      setBusy(false)
    }
  }

  return <section className="office-card review-panel">
    <h2>Monthly late penalties</h2>
    <p>Review this month’s assessment before posting it to unit statements.</p>
    <button type="button" disabled={busy} onClick={() => void run(async () => {
      setReview(await get<Review>(path + '/review'))
    })}>Review monthly penalties</button>
    {error && <p className="message error" role="alert">{error}</p>}
    {review?.postedRun ? <p className="message" role="status">Penalties posted on {review.postedRun.assessedOn}
      {' · '}{review.postedRun.entryCount} entries · {formatCentavos(review.postedRun.totalCentavos)}</p> : review && <>
      <p className="message">{review.monthlyPercent}% monthly rate · {review.graceDays}-day grace period · {review.assessedOn}</p>
      {review.monthlyPercent === 0 ? <p>The monthly penalty rate is off.</p> : review.totalCentavos === null ?
        <p>The assessment exceeds the supported amount.</p> : review.lines.length === 0 ?
          <p>No penalties are due for posting.</p> : <>
            <p><strong>{formatCentavos(review.totalCentavos)}</strong> across {review.lines.length} entries</p>
            <div className="audit-table-wrap" role="region" aria-label="Penalty assessment entries" tabIndex={0}>
              <table className="statement-table">
                <thead><tr><th scope="col">Unit</th><th scope="col">Original dues</th><th scope="col">Unpaid principal assessed</th>
                  <th scope="col">Penalty</th></tr></thead>
                <tbody>{review.lines.map(line => <tr key={line.chargeId}>
                  <td>{line.unitCode}</td><td>{line.spaceCode ?? 'Unit dues'}<small>Due {line.dueOn}</small></td>
                  <td>{formatCentavos(line.principalCentavos)}</td><td>{formatCentavos(line.amountCentavos)}</td>
                </tr>)}</tbody>
              </table>
            </div>
            {review.reviewHash && <button className="review-refresh" type="button" disabled={busy} onClick={() => void run(async () => {
              const postedRun = await post<Posted>(path, { assessedOn: review.assessedOn, reviewHash: review.reviewHash })
              setReview({ ...review, postedRun, reviewHash: null })
            })}>Post reviewed penalties</button>}
          </>}
    </>}
  </section>
}
