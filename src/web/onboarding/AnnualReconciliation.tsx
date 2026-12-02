import { useEffect, useState } from 'react'
import { describe, downloadReport, get, post } from './api'
import { formatCentavos, parseCentavos } from './money'
import { AnnualStatementPackage } from './AnnualStatementPackage'

type Fund = { fund: string; openingCentavos: number; collectionsCentavos: number; otherMovementCentavos: number;
  verifiedClosingCentavos: number; sourceReference: string; adjustmentNote: string | null }
type Ledger = { netCollectionsCentavos: number; expenses: { fund: string; amountCentavos: number }[] }
type Revision = { id: string; submittedBy: string; submittedAt: string; outcome: 'Signed' | 'Returned' | null;
  decidedAt: string | null; decisionReference: string | null; matchesLedger: boolean; funds: Fund[]; ledger: Ledger }
type Status = { year: number; ledgerSha256: string; ledger: Ledger; revisions: Revision[]; nextCursor: number | null }
const funds = ['Operating', 'Reserve']
const amountFields = [
  ['openingCentavos', 'Opening balance'], ['collectionsCentavos', 'Allocated net collections'],
  ['otherMovementCentavos', 'Other movement'], ['verifiedClosingCentavos', 'Verified closing balance'],
] as const
const date = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Manila' })
const spending = (ledger: Ledger, fund: string) => ledger.expenses.filter(row => row.fund === fund)
  .reduce((total, row) => total + row.amountCentavos, 0)

export function AnnualReconciliation({ path, canSubmit, canDecide, userId }: {
  path: string; canSubmit: boolean; canDecide: boolean; userId: string
}) {
  const [value, setValue] = useState<Status>()
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)
  const [loading, setLoading] = useState(true)
  const [draft, setDraft] = useState<string>()
  const [decision, setDecision] = useState<{ id: string; outcome: 'Signed' | 'Returned' }>()
  useEffect(() => {
    let mounted = true
    void get<Status>(path).then(result => { if (mounted) setValue(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
      .finally(() => { if (mounted) setLoading(false) })
    return () => { mounted = false }
  }, [path])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setMessage('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  return <section className="review-panel" aria-label="Annual statement reconciliation">
    <h3>Annual statement reconciliation</h3>
    {value && <p>Match {value.year} activity to the association’s supporting records before board sign-off.</p>}
    <button type="button" className="secondary" disabled={busy || loading} onClick={() => void run(async () => {
      setValue(await get<Status>(path))
      setDecision(undefined)
    })}>Refresh reconciliation</button>
    {loading && <p role="status">Loading reconciliation…</p>}
    {error && <p className="message error" role="alert">{error}</p>}
    {message && <p className="message" role="status">{message}</p>}
    {value && <>
      <dl className="statement-summary">
        <div><dt>Association net collections</dt><dd>{formatCentavos(value.ledger.netCollectionsCentavos)}</dd></div>
        {funds.map(fund => <div key={fund}><dt>{fund} approved expenses</dt><dd>{formatCentavos(spending(value.ledger, fund))}</dd></div>)}
      </dl>
      {canSubmit && !value.revisions.some(row => !row.outcome) && (draft ? <form onSubmit={event => {
        event.preventDefault()
        const entries = new FormData(event.currentTarget)
        const lines = funds.map(fund => ({ fund, ...Object.fromEntries(amountFields.map(([key]) => {
          const raw = String(entries.get(fund + key)).trim()
          return [key, raw.startsWith('-') ? -parseCentavos(raw.slice(1)) : parseCentavos(raw)]
        })), sourceReference: entries.get(fund + 'source'), adjustmentNote: entries.get(fund + 'adjustment') }))
        void run(async () => {
          await post(path, { id: draft, ledgerSha256: value.ledgerSha256, funds: lines })
          setDraft(undefined)
          setValue(await get<Status>(path))
          setMessage('Reconciliation submitted for board review.')
        })
      }}>
        <p>Allocate the association’s net collections across the funds. To calculate the closing balance, add allocated collections to the opening balance, subtract approved expenses, and include any other inflows or outflows.</p>
        {funds.map(fund => <fieldset className="review-panel" key={fund} disabled={busy}>
          <legend>{fund} fund</legend>
          <div className="grid">
            {amountFields.map(([key, label]) => <label className="field" key={key}>{label} (PHP)
              <input name={fund + key} inputMode="decimal" pattern="-?[0-9]+([.][0-9]{1,2})?" maxLength={18} required />
            </label>)}
            <label className="field">Supporting records reference<input name={fund + 'source'} maxLength={240} required /></label>
            <label className="field">Other movement explanation<input name={fund + 'adjustment'} maxLength={240} /></label>
          </div>
        </fieldset>)}
        <div className="actions"><button type="submit" disabled={busy}>Submit for sign-off</button>
          <button type="button" className="secondary" disabled={busy} onClick={() => setDraft(undefined)}>Cancel</button></div>
      </form> : <button type="button" disabled={busy} onClick={() => setDraft(crypto.randomUUID())}>Prepare reconciliation</button>)}
      {value.revisions.length === 0 ? <p>No reconciliation has been submitted for this year.</p> : value.revisions.map((row, index) =>
        <details key={row.id} className="review-panel" open={index === 0 ? true : undefined}>
          <summary>{row.outcome ?? 'Awaiting sign-off'} · Submitted {date.format(new Date(row.submittedAt))} PH</summary>
          {!row.matchesLedger && row.outcome !== 'Returned' && <p className="message">Recorded activity has changed since this revision was submitted.</p>}
          {row.funds.map(fund => <div key={fund.fund}>
            <h4>{fund.fund} fund</h4>
            <dl className="statement-summary">
              {amountFields.map(([key, label]) => <div key={key}><dt>{label}</dt><dd>{formatCentavos(fund[key])}</dd></div>)}
              <div><dt>Approved expenses</dt><dd>{formatCentavos(spending(row.ledger, fund.fund))}</dd></div>
            </dl>
            <p>Supporting records reference · {fund.sourceReference}</p>
            {fund.adjustmentNote && <p>Other movement · {fund.adjustmentNote}</p>}
          </div>)}
          {row.decidedAt && <p>{row.outcome === 'Signed' ? 'Board reference' : 'Return reason'} · {row.decisionReference} · {date.format(new Date(row.decidedAt))} PH</p>}
          {row.outcome === 'Signed' && <>
            <button type="button" className="secondary" disabled={busy}
              onClick={() => void run(() => downloadReport(path + '/' + row.id + '/statement.csv'))}>Download signed reconciliation CSV</button>
            <AnnualStatementPackage path={path + '/' + row.id + '/packages'} canPrepare={canSubmit} />
          </>}
          {canDecide && !row.outcome && row.submittedBy !== userId && (decision?.id === row.id ? <form className="opening-upload" onSubmit={event => {
            event.preventDefault()
            const reference = new FormData(event.currentTarget).get('reference')
            void run(async () => {
              await post(path + '/' + row.id + '/decision', { outcome: decision.outcome, reference })
              setDecision(undefined)
              setValue(await get<Status>(path))
              setMessage(decision.outcome === 'Signed' ? 'Board sign-off recorded.' : 'Reconciliation returned to the treasurer.')
            })
          }}>
            <label className="field">{decision.outcome === 'Signed' ? 'Board resolution reference' : 'Reason for return'}
              <input name="reference" maxLength={240} required disabled={busy} /></label>
            <button type="submit" disabled={busy}>{decision.outcome === 'Signed' ? 'Record sign-off' : 'Confirm return'}</button>
            <button type="button" className="secondary" disabled={busy} onClick={() => setDecision(undefined)}>Cancel</button>
          </form> : <div className="actions">
            <button type="button" disabled={busy || !row.matchesLedger} onClick={() => setDecision({ id: row.id, outcome: 'Signed' })}>Sign reconciliation</button>
            <button type="button" className="secondary" disabled={busy} onClick={() => setDecision({ id: row.id, outcome: 'Returned' })}>Return for changes</button>
          </div>)}
        </details>)}
      {value.nextCursor != null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
        const next = await get<Status>(path + '?before=' + value.nextCursor)
        setValue({ ...next, revisions: [...value.revisions, ...next.revisions] })
      })}>Load older revisions</button>}
    </>}
  </section>
}
