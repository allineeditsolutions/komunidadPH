import { useEffect, useState } from 'react'
import { describe, downloadReport, get, post } from './api'
import { BillingEmail } from './BillingEmail'

type RequestItem = { id: string; requesterId: string | null; kind: string; details: string;
  requestedAt: string; closedAt: string | null; outcome: string | null; response: string | null; exportAvailableUntil: string | null;
  notifyByEmail: boolean; emailStatus: string | null }
type Page = { items: RequestItem[]; nextCursor: number | null }
const kinds: Record<string, string> = { Access: 'Access my data', Correction: 'Correct my data', Export: 'Request a data export' }
export type PrivacyRequestKind = 'Correction' | 'Export'
const date = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Manila' })
const emailStatusLabels: Record<string, string> = {
  NotAttempted: 'Email update pending.',
  Attempted: 'Email attempt recorded. Relay result unavailable.',
  Submitted: 'Email submitted to the mail relay.',
  Unconfirmed: 'The mail relay did not confirm email submission.',
  Unavailable: 'The mail relay is unavailable. Try again when service is restored.',
  NoVerifiedEmail: 'The requester needs a verified association email address.',
  NotEligible: 'The requester no longer has eligible association access.',
  NotRequested: 'Email updates are off for this request.',
}

export function PrivacyRequests({ tenant, canSubmit, canReview, userId, initialKind }: {
  tenant: string; canSubmit: boolean; canReview: boolean; userId: string; initialKind?: PrivacyRequestKind
}) {
  const [review, setReview] = useState(canReview && !initialKind)
  return <>
    <div className="office-heading"><h1>Privacy requests</h1>
      <p>{review ? 'Review and respond to requests for this association.' : 'Request access to, correction of, or a copy of your own data.'}</p>
    </div>
    {canSubmit && canReview && <div className="actions compliance-actions">
      <button type="button" className="secondary" aria-pressed={!review} onClick={() => setReview(false)}>My requests</button>
      <button type="button" className="secondary" aria-pressed={review} onClick={() => setReview(true)}>Review queue</button>
    </div>}
    <RequestPanel key={tenant + ':' + review} tenant={tenant} review={review} userId={userId} initialKind={initialKind} />
  </>
}

function RequestPanel({ tenant, review, userId, initialKind }: {
  tenant: string; review: boolean; userId: string; initialKind?: PrivacyRequestKind
}) {
  const root = '/associations/' + tenant + '/privacy-requests'
  const [openOnly, setOpenOnly] = useState(true)
  const listPath = review ? root + '/review?openOnly=' + openOnly : root
  const [page, setPage] = useState<Page>()
  const [reload, setReload] = useState(0)
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')
  const [draft, setDraft] = useState<{ id: string; kind?: PrivacyRequestKind } | undefined>(() =>
    !review && initialKind ? { id: crypto.randomUUID(), kind: initialKind } : undefined)
  const [closing, setClosing] = useState<string>()
  const [outcome, setOutcome] = useState('Resolved')

  useEffect(() => {
    let active = true
    setLoading(true)
    setPage(undefined)
    void get<Page>(listPath).then(result => { if (active) setPage(result) })
      .catch(cause => { if (active) setError(describe(cause)) })
      .finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [listPath, reload])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setStatus('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  return <>
    <div className="actions compliance-actions">
      {!review && !draft && <button type="button" disabled={busy} onClick={() => setDraft({ id: crypto.randomUUID() })}>New privacy request</button>}
      <button type="button" className="secondary" disabled={busy || loading} onClick={() => {
        setError('')
        setReload(value => value + 1)
      }}>Refresh requests</button>
      {review && <label className="check"><input type="checkbox" checked={!openOnly} disabled={busy}
        onChange={event => { setError(''); setClosing(undefined); setOpenOnly(!event.target.checked) }} /> Show closed requests</label>}
    </div>
    {error && <p className="message error" role="alert">{error}</p>}
    {status && <p className="message" role="status">{status}</p>}
    {!review && <BillingEmail path={root + '/email-contact'} purpose="Privacy" />}
    {draft && <section className="office-card compliance-editor">
      <h2>New privacy request</h2>
      <form className="privacy-request-form" onSubmit={event => {
        event.preventDefault()
        const values = new FormData(event.currentTarget)
        void run(async () => {
          await post(root, { id: draft.id, kind: values.get('kind'), details: values.get('details'), notifyByEmail: values.has('notifyByEmail') })
          setDraft(undefined)
          setStatus('Privacy request submitted.')
          setReload(value => value + 1)
        })
      }}>
        <div className="field">
          <label htmlFor="privacy-request-kind">Request type</label>
          <select id="privacy-request-kind" name="kind" defaultValue={draft.kind}>
            {Object.entries(kinds).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
          </select>
        </div>
        <label className="field">Request details<textarea name="details" maxLength={2000} rows={4} required
          aria-describedby="privacy-request-hint" /></label>
        <p id="privacy-request-hint">Describe what you need. Keep passwords and identification numbers out of this request.</p>
        <label className="check"><input name="notifyByEmail" type="checkbox" /> Email my verified association address when this request closes</label>
        <div className="actions"><button type="submit" disabled={busy}>Submit request</button>
          <button type="button" className="secondary" disabled={busy} onClick={() => setDraft(undefined)}>Cancel</button></div>
      </form>
    </section>}
    {loading && <p role="status">Loading privacy requests…</p>}
    {page && !loading && <section className="office-card" aria-label={review ? 'Privacy review queue' : 'My privacy request history'}>
      {page.items.length === 0 ? <p className="dashboard-empty">{review && openOnly ? 'No open privacy requests.' : 'No privacy requests to show.'}</p> :
        page.items.map(item => <article key={item.id} className="announcement-item">
          <header>
            <div><h2>{kinds[item.kind]}</h2><small>{item.outcome ?? 'Open'}</small></div>
            <time dateTime={item.requestedAt}>{date.format(new Date(item.requestedAt))} PH</time>
          </header>
          {review && item.requesterId && <p className="privacy-request-account">Requester account {item.requesterId}</p>}
          <p className="announcement-body">{item.details}</p>
          {item.response && <div className="privacy-request-response">
            <strong>Officer response</strong>
            <p className="announcement-body">{item.response}</p>
            {item.closedAt && <time dateTime={item.closedAt}>{date.format(new Date(item.closedAt))} PH</time>}
          </div>}
          {item.notifyByEmail && !item.emailStatus && <small>Email update requested.</small>}
          {review && item.emailStatus && <div className="actions">
            <small>{emailStatusLabels[item.emailStatus]}</small>
            {item.emailStatus === 'NotAttempted' && item.requesterId !== userId &&
              <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
                const result = await post<{ status: string }>(root + '/review/' + item.id + '/email', {})
                if (['Unavailable', 'NoVerifiedEmail', 'NotEligible', 'NotRequested'].includes(result.status)) {
                  setStatus(emailStatusLabels[result.status])
                }
                setReload(value => value + 1)
              })}>Send email update</button>}
          </div>}
          {item.exportAvailableUntil && <div className="actions">
            {Date.parse(item.exportAvailableUntil) > Date.now() ? <>
              {!review && <button type="button" className="secondary" disabled={busy}
                onClick={() => void run(() => downloadReport(root + '/' + item.id + '/export', 'komunidad-personal-data.json'))}>
                Download data export (JSON)
              </button>}
              <small>Export available until {date.format(new Date(item.exportAvailableUntil))} PH</small>
            </> : <small>Export expired {date.format(new Date(item.exportAvailableUntil))} PH</small>}
          </div>}
          {review && !item.closedAt && item.requesterId !== userId && (closing === item.id ?
            <form className="privacy-request-form" onSubmit={event => {
              event.preventDefault()
              const values = new FormData(event.currentTarget)
              void run(async () => {
                const approveExport = values.has('approveExport')
                await post(root + '/review/' + item.id + '/close', { outcome, response: values.get('response'), approveExport })
                setClosing(undefined)
                setStatus(approveExport ? 'Export approved. The requester can download it from their history for seven days.'
                  : 'Response posted. The requester can see it in their request history.')
                setReload(value => value + 1)
              })
            }}>
              <div className="field">
                <label htmlFor="privacy-request-outcome">Outcome</label>
                <select id="privacy-request-outcome" value={outcome} onChange={event => setOutcome(event.target.value)}>
                  <option value="Resolved">Resolved</option><option value="Declined">Declined</option>
                </select>
              </div>
              {item.kind === 'Export' && outcome === 'Resolved' && <>
                <label className="check"><input name="approveExport" type="checkbox" aria-describedby="privacy-export-scope" />
                  Enable a seven-day data export for the requester</label>
                <p id="privacy-export-scope">The JSON file contains the requester’s membership, unit access, deposit submission summaries, and privacy request statuses for this association.</p>
              </>}
              <label className="field">Response to requester<textarea name="response" maxLength={2000} rows={3} required /></label>
              <div className="actions"><button type="submit" disabled={busy}>Post response and close</button>
                <button type="button" className="secondary" disabled={busy} onClick={() => setClosing(undefined)}>Cancel</button></div>
            </form> : <button type="button" className="secondary" disabled={busy}
              aria-label={'Review ' + kinds[item.kind]} onClick={() => { setOutcome('Resolved'); setClosing(item.id) }}>Review request</button>)}
        </article>)}
      {page.nextCursor != null && <button type="button" className="secondary" disabled={busy}
        onClick={() => void run(async () => {
          const next = await get<Page>(listPath + (review ? '&' : '?') + 'before=' + page.nextCursor)
          setPage({ ...next, items: [...page.items, ...next.items] })
        })}>Load more requests</button>}
    </section>}
  </>
}
