import { useEffect, useRef, useState } from 'react'
import { describe, get, post, readBase64 } from './api'
import { formatCentavos, parseCentavos } from './money'

type Deposit = { id: string; unitCode: string; amountCentavos: number; bank: string; reference: string;
  submittedAt: string; status: 'Pending' | 'Verified' | 'Rejected' | 'Reconciled' | 'Corrected'; rejectionReason: string | null;
  canReconcile?: boolean; canCorrect?: boolean; statementMatch?: { statementOn: string; statementReference: string } | null }
type Page = { items: Deposit[]; nextCursor: number | null }
type ReviewAction = 'proof' | 'reject' | 'match' | 'correct'
const actionLabels: Record<ReviewAction, string> = {
  proof: 'Deposit proof', reject: 'Reject deposit', match: 'Reconcile deposit', correct: 'Correct verified deposit',
}

const submittedDate = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Manila' })


export function BankDeposits({ path, review = false, onPosted, initialUpload = false }: {
  path: string; review?: boolean; onPosted?: () => void; initialUpload?: boolean
}) {
  const [page, setPage] = useState<Page>()
  const [pendingOnly, setPendingOnly] = useState(true)
  const [version, setVersion] = useState(0)
  const [requestId, setRequestId] = useState<string | undefined>(() => initialUpload && !review ? crypto.randomUUID() : undefined)
  const [selected, setSelected] = useState<{ deposit: Deposit; action: ReviewAction }>()
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')
  const [busy, setBusy] = useState(false)
  const [proofStatus, setProofStatus] = useState<'loading' | 'ready' | 'failed'>('loading')
  const dialog = useRef<HTMLDialogElement>(null)
  const amount = useRef<HTMLInputElement>(null)
  const query = path + '?limit=20' + (review ? '&pendingOnly=' + pendingOnly : '')

  useEffect(() => {
    let mounted = true
    void get<Page>(query).then(result => { if (mounted) setPage(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [query, version])

  useEffect(() => {
    const element = dialog.current
    element?.showModal()
    return () => element?.close()
  }, [selected])

  useEffect(() => { if (initialUpload) amount.current?.focus() }, [initialUpload])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setStatus('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  function update(message: string) {
    setSelected(undefined)
    setRequestId(undefined)
    setStatus(message)
    setVersion(value => value + 1)
  }

  function open(deposit: Deposit, action: ReviewAction = 'proof') {
    setError('')
    setProofStatus('loading')
    setSelected({ deposit, action })
  }

  async function submitDecision(deposit: Deposit, action: ReviewAction, form: FormData) {
    const target = path + '/' + deposit.id
    if (action === 'match') {
      const amountCentavos = parseCentavos(String(form.get('amount')))
      if (amountCentavos !== deposit.amountCentavos) { setError('The bank statement amount must match this deposit.'); return }
      await post<Deposit>(target + '/reconcile', {
        statementOn: form.get('statementOn'), statementReference: form.get('statementReference'), amountCentavos,
      })
      update('Bank statement match recorded.')
    } else if (action === 'correct') {
      await post<Deposit>(target + '/correct', { reason: form.get('reason') })
      update('Correction posted to the unit statement.')
      onPosted?.()
    } else {
      const approved = action === 'proof'
      await post<Deposit>(target + '/decision', { approved, reason: form.get('reason') })
      update(approved ? 'Deposit verified and posted to the unit statement.' : 'Deposit rejected. The reason is visible to the payer.')
      if (approved) onPosted?.()
    }
  }

  return <section className={review ? 'office-card review-panel' : 'deposit-panel'}>
    <div className="unit-drawer-head">
      <h2>{review ? 'Bank deposit review' : 'Bank deposits'}</h2>
      {!review && !requestId && <button type="button" className="secondary"
        onClick={() => { setError(''); setRequestId(crypto.randomUUID()) }}>Upload deposit slip</button>}
      {review && <label><input type="checkbox" checked={pendingOnly} disabled={busy}
        onChange={event => { setPage(undefined); setError(''); setPendingOnly(event.target.checked) }} /> Pending only</label>}
    </div>
    {requestId && <form className="deposit-form" onSubmit={event => {
      event.preventDefault()
      const form = new FormData(event.currentTarget)
      const amountCentavos = parseCentavos(String(form.get('amount')))
      const file = form.get('proof')
      void run(async () => {
        if (!Number.isSafeInteger(amountCentavos) || amountCentavos < 1 || amountCentavos > 9_000_000_000_000) {
          setError('Enter a valid amount in pesos.')
          return
        }
        if (!(file instanceof File) || file.size < 1 || file.size > 2 * 1024 * 1024) {
          setError('Choose a PNG or JPEG deposit slip up to 2 MB.')
          return
        }
        await post<Deposit>(path, { requestId, amountCentavos, bank: form.get('bank'),
          reference: form.get('reference'), proof: await readBase64(file) })
        update('Deposit slip submitted for review.')
      })
    }}>
      <label className="field">Amount deposited (PHP)<input ref={amount} name="amount" inputMode="decimal"
        pattern="[0-9]+([.][0-9]{1,2})?" required disabled={busy} /></label>
      <label className="field">Bank or provider<input name="bank" maxLength={60} required disabled={busy} /></label>
      <label className="field">Deposit reference<input name="reference" maxLength={80} required disabled={busy} /></label>
      <label className="field">Deposit slip (PNG or JPEG, up to 2 MB)<input type="file" name="proof" accept="image/png,image/jpeg" required disabled={busy} /></label>
      <div className="actions">
        <button type="button" className="secondary" disabled={busy} onClick={() => { setRequestId(undefined); setError('') }}>Cancel</button>
        <button disabled={busy}>Submit deposit slip</button>
      </div>
    </form>}
    {!page && !error && <p role="status">Loading deposits…</p>}
    {page && (page.items.length > 0 ? <div className="audit-table-wrap" tabIndex={0} role="region" aria-label="Bank deposits">
      <table className="statement-table">
        <thead><tr><th scope="col">Submitted</th>{review && <th scope="col">Unit</th>}<th scope="col">Bank and reference</th>
          <th scope="col">Amount</th><th scope="col">Status</th>{review && <th scope="col">Actions</th>}</tr></thead>
        <tbody>{page.items.map(deposit => <tr key={deposit.id}>
          <td><time dateTime={deposit.submittedAt}>{submittedDate.format(new Date(deposit.submittedAt))}</time></td>
          {review && <td>{deposit.unitCode}</td>}
          <td>{deposit.bank}<small>{deposit.reference}</small></td>
          <td>{formatCentavos(deposit.amountCentavos)}</td>
          <td>{deposit.status}{deposit.rejectionReason && <small>{deposit.rejectionReason}</small>}
            {deposit.statementMatch && <small>{deposit.statementMatch.statementOn} · {deposit.statementMatch.statementReference}</small>}</td>
          {review && <td><div className="actions">
            <button className="secondary" type="button" disabled={busy}
              aria-label={`View proof for ${deposit.reference}`} onClick={() => open(deposit)}>View proof</button>
            {deposit.canReconcile && <button type="button" disabled={busy} onClick={() => open(deposit, 'match')}>Reconcile</button>}
            {deposit.canCorrect && <button className="secondary" type="button" disabled={busy} onClick={() => open(deposit, 'correct')}>Correct</button>}
            {deposit.status !== 'Pending' && <button className="secondary" type="button" disabled={busy}
              aria-label={`Send decision email for ${deposit.reference}`} onClick={() => void run(async () => {
                const result = await post<{ status: string }>(path + '/' + deposit.id + '/decision-email', {})
                setStatus(result.status === 'Submitted' ? 'Decision email submitted to the mail relay.'
                  : result.status === 'NoRecipient' ? 'The submitter has no eligible verified billing email.'
                  : 'Mail relay submission is unconfirmed. The in-app decision is available.')
              })}>Send decision email</button>}
          </div></td>}
        </tr>)}</tbody>
      </table>
    </div> : <p>{review && pendingOnly ? 'No deposits awaiting review.' : 'No bank deposits recorded.'}</p>)}
    {page?.nextCursor != null && <button type="button" className="secondary review-refresh" disabled={busy}
      onClick={() => void run(async () => {
        const next = await get<Page>(query + '&before=' + page.nextCursor)
        setPage({ ...next, items: [...page.items, ...next.items] })
      })}>Load more deposits</button>}
    {selected && <dialog className="payment-dialog" ref={dialog} aria-label={actionLabels[selected.action]}
      onCancel={event => { event.preventDefault(); if (!busy) setSelected(undefined) }}>
      <form key={selected.action} onSubmit={event => {
        event.preventDefault()
        if (busy || (selected.action === 'proof' && (proofStatus !== 'ready' || selected.deposit.status !== 'Pending'))) return
        const form = new FormData(event.currentTarget)
        void run(() => submitDecision(selected.deposit, selected.action, form))
      }}>
        <h2>{actionLabels[selected.action]}</h2>
        <p>{selected.deposit.unitCode} · {selected.deposit.bank} · {selected.deposit.reference} · {formatCentavos(selected.deposit.amountCentavos)}</p>
        {selected.action === 'proof' && <>
          <img className="deposit-proof" src={'/api/v1' + path + '/' + selected.deposit.id + '/proof'} alt="Submitted deposit slip"
            onLoad={() => setProofStatus('ready')} onError={() => setProofStatus('failed')} />
          {proofStatus === 'failed' && <p role="alert">The deposit slip could not be displayed.</p>}
        </>}
        {selected.action === 'match' && <>
          <label className="field">Bank statement date<input name="statementOn" type="date" required autoFocus disabled={busy} /></label>
          <label className="field">Bank statement reference<input name="statementReference" maxLength={80} required disabled={busy} /></label>
          <label className="field">Bank statement amount (PHP)<input name="amount" inputMode="decimal" pattern="[0-9]+([.][0-9]{1,2})?"
            required disabled={busy} /></label>
        </>}
        {(selected.action === 'reject' || selected.action === 'correct') && <>
          {selected.action === 'correct' && <p>The unit statement will retain the original credit and add an offset.</p>}
          <label className="field">{selected.action === 'reject' ? 'Reason for rejection' : 'Reason for correction'}
            <input name="reason" maxLength={240} required autoFocus disabled={busy} /></label>
        </>}
        {error && <p className="message error" role="alert">{error}</p>}
        <div className="actions">
          <button type="button" className="secondary" disabled={busy} onClick={() => setSelected(undefined)}>Close</button>
          {selected.action !== 'proof' ? <button disabled={busy}>{actionLabels[selected.action]}</button>
            : selected.deposit.status === 'Pending' && <>
              <button type="button" className="secondary" disabled={busy} onClick={() => open(selected.deposit, 'reject')}>Reject</button>
              <button disabled={busy || proofStatus !== 'ready'}>Verify and post</button>
            </>}
        </div>
      </form>
    </dialog>}
    {error && !selected && <p className="message error" role="alert">{error}</p>}
    {status && <p className="message" role="status">{status}</p>}
  </section>
}
