import { useEffect, useRef, useState } from 'react'
import { describe, get, post } from './api'
import { BillingEmail } from './BillingEmail'

type Notice = { id: string; title: string; body: string; emergency: boolean; publishedAt: string }
export type AnnouncementFeed = { items: Notice[]; nextCursor: number | null }
type EmailReceipt = { submitted: number; unconfirmed: number; pending: number; awaitingVerifiedEmail: number; remaining: number }
type SmsReceipt = { submitted: number; unconfirmed: number; skipped: number; pending: number; remaining: number; gatewayAvailable: boolean }
const posted = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Manila' })

export function Announcements({ tenant, canPublish }: { tenant: string; canPublish: boolean }) {
  const path = '/associations/' + tenant + '/announcements'
  const [feed, setFeed] = useState<AnnouncementFeed>()
  const [reload, setReload] = useState(0)
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [draft, setDraft] = useState<{ id: string; emergency: boolean }>()
  const [withdrawal, setWithdrawal] = useState<string>()
  const [emailReview, setEmailReview] = useState<{ id: string; receipt: EmailReceipt }>()
  const [smsReview, setSmsReview] = useState<{ id: string; receipt: SmsReceipt }>()
  const [error, setError] = useState('')
  const [draftError, setDraftError] = useState('')
  const [status, setStatus] = useState('')
  const dialog = useRef<HTMLDialogElement>(null)

  useEffect(() => {
    let active = true
    setLoading(true)
    void get<AnnouncementFeed>(path).then(value => { if (active) setFeed(value) })
      .catch(cause => { if (active) setError(describe(cause)) })
      .finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [path, reload])

  useEffect(() => {
    if (draft) dialog.current?.showModal()
  }, [draft])

  function openDraft(emergency: boolean) {
    setDraftError('')
    setDraft({ id: crypto.randomUUID(), emergency })
  }

  async function run(action: () => Promise<void>, onError = setError) {
    setBusy(true)
    setError('')
    setDraftError('')
    setStatus('')
    try { await action() } catch (cause) { onError(describe(cause)) } finally { setBusy(false) }
  }

  return <>
    <div className="office-heading">
      <h1>Announcements</h1>
      <p>Notices and emergency updates from your association.</p>
    </div>
    <div className="actions compliance-actions">
      {canPublish && <button type="button" disabled={busy} onClick={() => openDraft(false)}>New announcement</button>}
      {canPublish && <button type="button" className="secondary" disabled={busy}
        onClick={() => openDraft(true)}>Emergency notice</button>}
      <button type="button" className="secondary" disabled={busy || loading} onClick={() => {
        setError('')
        setReload(value => value + 1)
      }}>Refresh announcements</button>
    </div>
    {error && <p className="message error" role="alert">{error}</p>}
    {status && <p className="message" role="status">{status}</p>}
    {loading && <p role="status">Loading announcements…</p>}
    {!loading && feed && <section className="office-card announcement-feed" aria-label="Association announcements">
      {feed.items.length === 0 ? <p className="dashboard-empty">No announcements have been published yet.</p> :
        feed.items.map(item => <article key={item.id} className="announcement-item">
          <header>
            <div><h2>{item.title}</h2>{item.emergency && <span className="announcement-emergency">Emergency</span>}</div>
            <time dateTime={item.publishedAt}>{posted.format(new Date(item.publishedAt))} PH</time>
          </header>
          <p className="announcement-body">{item.body}</p>
          {canPublish && <div className="actions">
            {withdrawal === item.id ? <>
              <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
                await post(path + '/' + item.id + '/withdraw', {})
                setWithdrawal(undefined)
                if (smsReview?.id === item.id) setSmsReview(undefined)
                setStatus('Announcement withdrawn.')
                setReload(value => value + 1)
              })}>Confirm withdrawal</button>
              <button type="button" className="secondary" disabled={busy} onClick={() => setWithdrawal(undefined)}>Cancel</button>
            </> : <button type="button" className="secondary" disabled={busy} aria-label={'Withdraw ' + item.title}
              onClick={() => setWithdrawal(item.id)}>Withdraw</button>}
            <button type="button" className="secondary" disabled={busy} aria-label={'Review email delivery for ' + item.title}
              onClick={() => void run(async () => {
                setEmailReview({ id: item.id, receipt: await get<EmailReceipt>(path + '/' + item.id + '/email') })
                setSmsReview(undefined)
              })}>Review email delivery</button>
            <button type="button" className="secondary" disabled={busy} aria-label={'Review SMS delivery for ' + item.title}
              onClick={() => void run(async () => {
                setSmsReview({ id: item.id, receipt: await get<SmsReceipt>(path + '/' + item.id + '/sms') })
                setEmailReview(undefined)
              })}>Review SMS delivery</button>
          </div>}
          {smsReview?.id === item.id && <div className="message" role="region" aria-label={'SMS delivery for ' + item.title}>
            <p>{item.emergency ? 'Eligible residents with verified association mobile numbers can receive this emergency reminder.'
              : 'Eligible residents who opted in to community updates can receive this reminder on their verified association mobile number.'}</p>
            {!smsReview.receipt.gatewayAvailable && <p>SMS delivery is currently unavailable.</p>}
            <p role="status">{smsReview.receipt.submitted} submitted to gateway · {smsReview.receipt.unconfirmed} unconfirmed ·{' '}
              {smsReview.receipt.skipped} skipped · {smsReview.receipt.pending} awaiting a recorded outcome ·{' '}
              {smsReview.receipt.remaining} ready to text</p>
            <div className="actions">
              <button type="button" disabled={busy || !smsReview.receipt.gatewayAvailable || smsReview.receipt.remaining === 0}
                onClick={() => void run(async () => {
                  setSmsReview({ id: item.id, receipt: await post<SmsReceipt>(path + '/' + item.id + '/sms', {}) })
                })}>Send SMS batch</button>
              <button type="button" className="secondary" disabled={busy} onClick={() => setSmsReview(undefined)}>Close SMS review</button>
            </div>
          </div>}
          {emailReview?.id === item.id && <div className="message" role="region" aria-label={'Email delivery for ' + item.title}>
            <p>Recipients receive a sign-in link. The announcement stays in the app.</p>
            <p role="status">{emailReview.receipt.submitted} submitted to relay · {emailReview.receipt.unconfirmed} unconfirmed ·{' '}
              {emailReview.receipt.pending} awaiting a recorded outcome · {emailReview.receipt.remaining} ready to email ·{' '}
              {emailReview.receipt.awaitingVerifiedEmail} without a verified address</p>
            <div className="actions">
              <button type="button" disabled={busy || emailReview.receipt.remaining === 0} onClick={() => void run(async () => {
                setEmailReview({ id: item.id, receipt: await post<EmailReceipt>(path + '/' + item.id + '/email', {}) })
              })}>Send email batch</button>
              <button type="button" className="secondary" disabled={busy} onClick={() => setEmailReview(undefined)}>Close email review</button>
            </div>
          </div>}
        </article>)}
      {feed.nextCursor != null && <button type="button" className="secondary" disabled={busy}
        onClick={() => void run(async () => {
          const next = await get<AnnouncementFeed>(path + '?before=' + feed.nextCursor)
          setFeed({ ...next, items: [...feed.items, ...next.items] })
        })}>Load more announcements</button>}
    </section>}
    <BillingEmail key={tenant} path={path + '/email-contact'} purpose="Announcement" />
    <dialog ref={dialog} className="payment-dialog" aria-labelledby="announcement-compose-title"
      onCancel={event => { if (busy) event.preventDefault() }} onClose={() => setDraft(undefined)}>
      {draft && <>
        <h2 id="announcement-compose-title">{draft.emergency ? 'Publish an emergency notice' : 'New announcement'}</h2>
        {draft.emergency && <p>Use this for urgent updates. Residents will see it marked as an emergency in the app.</p>}
        <form className="announcement-compose" onSubmit={event => {
          event.preventDefault()
          const values = new FormData(event.currentTarget)
          void run(async () => {
            await post(path, { ...draft, title: values.get('title'), body: values.get('body'),
              emergencyConfirmed: values.has('confirmed') })
            dialog.current?.close()
            setStatus('Announcement published.')
            setReload(value => value + 1)
          }, setDraftError)
        }}>
          <label className="field">Title<input name="title" required maxLength={120} /></label>
          <label className="field">Message<textarea name="body" rows={5} required maxLength={4000} /></label>
          {draft.emergency && <label className="check"><input name="confirmed" type="checkbox" required />
            I confirm this is an emergency notice.</label>}
          {draftError && <p className="message error" role="alert">{draftError}</p>}
          <div className="actions">
            <button type="button" className="secondary" disabled={busy} onClick={() => dialog.current?.close()}>Cancel</button>
            <button type="submit" disabled={busy}>Publish in app</button>
          </div>
        </form>
      </>}
    </dialog>
  </>
}
