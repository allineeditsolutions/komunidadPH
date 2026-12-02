import { useEffect, useState } from 'react'
import { ChargeDisputeDialog } from './ChargeDisputeDialog'
import { describe, get } from './api'
import { formatCentavos } from './money'

type Dispute = { chargeId: string; unitCode: string; spaceCode: string | null; dueOn: string; amountCentavos: number; isPenalty: boolean;
  reason: string; filedAt: string; status: 'Open' | 'Upheld' | 'Waived'; canDecide: boolean; decisionReason: string | null }
type Page = { items: Dispute[]; nextCursor: number | null }

export function ChargeDisputes({ tenant }: { tenant: string }) {
  const path = '/associations/' + tenant + '/units/charge-disputes'
  const [page, setPage] = useState<Page>()
  const [openOnly, setOpenOnly] = useState(true)
  const [decision, setDecision] = useState<{ dispute: Dispute; waived: boolean }>()
  const [revision, setRevision] = useState(0)
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')
  const [loadingMore, setLoadingMore] = useState(false)
  const query = path + '?openOnly=' + openOnly

  useEffect(() => {
    let mounted = true
    setPage(undefined)
    setError('')
    void get<Page>(query).then(result => { if (mounted) setPage(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [query, revision])

  return <>
    <div className="office-heading"><h1>Disputes</h1><p>Review charge disputes. Residents can see decisions on their statements.</p></div>
    <section className="office-card review-panel" aria-label="Charge disputes">
      <label className="check"><input type="checkbox" checked={openOnly} disabled={loadingMore}
        onChange={event => { setStatus(''); setOpenOnly(event.target.checked) }} /> Open disputes only</label>
      {status && <p className="message" role="status">{status}</p>}
      {error && <p className="message error" role="alert">{error}</p>}
      {!page && !error && <p role="status">Loading disputes…</p>}
      {page?.items.length === 0 && <p>{openOnly ? 'No open disputes.' : 'No disputes have been filed.'}</p>}
      {!!page?.items.length && <ul className="invites dispute-list">{page.items.map(dispute =>
        <li key={dispute.chargeId}>
          <div>
            <strong>Unit {dispute.unitCode} · {dispute.status}</strong>
            <small>{dispute.isPenalty && 'Late penalty · '}{dispute.spaceCode ?? 'Unit dues'} · {formatCentavos(dispute.amountCentavos)}
              {' · '}{dispute.isPenalty ? 'Assessed' : 'Due'} {dispute.dueOn}</small>
            <p>{dispute.reason}</p>
            {dispute.decisionReason && <p>{dispute.decisionReason}</p>}
          </div>
          {dispute.canDecide && <div className="actions">
            <button type="button" className="secondary" disabled={loadingMore}
              onClick={() => setDecision({ dispute, waived: false })}>Uphold charge</button>
            <button type="button" disabled={loadingMore} onClick={() => setDecision({ dispute, waived: true })}>Waive charge</button>
          </div>}
        </li>)}</ul>}
      {page?.nextCursor != null && <button className="secondary review-refresh" type="button" disabled={loadingMore}
        onClick={async () => {
          setLoadingMore(true)
          setError('')
          try {
            const next = await get<Page>(query + '&before=' + page.nextCursor)
            setPage({ ...next, items: [...page.items, ...next.items] })
          } catch (cause) {
            setError(describe(cause))
          } finally {
            setLoadingMore(false)
          }
        }}>Load more disputes</button>}
    </section>
    {decision && <ChargeDisputeDialog path={path + '/' + decision.dispute.chargeId + '/decision'} waived={decision.waived}
      summary={`Unit ${decision.dispute.unitCode} · ${decision.dispute.isPenalty ? 'Late penalty · ' : ''}${formatCentavos(decision.dispute.amountCentavos)}`}
      onClose={() => setDecision(undefined)} onSaved={() => {
        setDecision(undefined)
        setStatus('Decision recorded.')
        setRevision(value => value + 1)
      }} />}
  </>
}
