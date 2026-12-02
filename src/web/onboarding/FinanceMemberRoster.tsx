import { useEffect, useState } from 'react'
import { describe, downloadReport, get, post, postForm } from './api'

type Roster = { id: string; asOf: string; rowCount: number; capturedAt: string; recordedAt: string | null;
  secretary: string | null; president: string | null }
type RosterPage = { items: Roster[]; nextCursor: number | null }
const timestamp = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Manila' })

export function FinanceMemberRoster({ path }: { path: string }) {
  const rosters = path + '/member-rosters'
  const [page, setPage] = useState<RosterPage>()
  const [captureId, setCaptureId] = useState<string>()
  const [recording, setRecording] = useState<string>()
  const [busy, setBusy] = useState(false)
  const [loading, setLoading] = useState(true)
  const [status, setStatus] = useState('')
  const [error, setError] = useState('')

  useEffect(() => {
    let mounted = true
    void get<RosterPage>(rosters).then(result => { if (mounted) setPage(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
      .finally(() => { if (mounted) setLoading(false) })
    return () => { mounted = false }
  }, [rosters])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setStatus('')
    setError('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  return <>
    <p>The draft lists current owners and co-owners from property records. Use the official membership register to confirm the master list.</p>
    <div className="actions">
      <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
        await downloadReport(path + '/members.csv')
        setStatus('Member list downloaded.')
      })}>Download draft CSV</button>
      <button type="button" disabled={busy || loading} onClick={() => {
        const id = captureId ?? crypto.randomUUID()
        setCaptureId(id)
        void run(async () => {
          await post(rosters, { id })
          setCaptureId(undefined)
          setPage(await get<RosterPage>(rosters))
          setStatus('Roster reference saved.')
        })
      }}>Save roster reference</button>
      <button type="button" className="secondary" disabled={busy || loading}
        onClick={() => void run(async () => setPage(await get<RosterPage>(rosters)))}>Refresh roster history</button>
    </div>
    {status && <p role="status">{status}</p>}
    {error && <p className="message error" role="alert">{error}</p>}
    {loading && <p role="status">Loading roster history…</p>}
    {page && <section className="review-panel" aria-label="HOA roster certification history">
      <h3>Roster certification history</h3>
      {page.items.length === 0 && <p>No roster references saved yet.</p>}
      {page.items.map(item => <div key={item.id} className="review-panel">
        <h4>{item.recordedAt ? 'Signed roster on record' : 'Awaiting signed roster'}</h4>
        <p>Reference captured {timestamp.format(new Date(item.capturedAt))} PH · {item.rowCount} property records</p>
        {item.recordedAt && <p>Secretary {item.secretary} · President {item.president} · Recorded {timestamp.format(new Date(item.recordedAt))} PH</p>}
        <div className="actions">
          <button type="button" className="secondary" disabled={busy}
            onClick={() => void run(() => downloadReport(rosters + '/' + item.id + '/reference.csv'))}>Download reference CSV</button>
          {item.recordedAt ? <button type="button" disabled={busy}
            onClick={() => void run(() => downloadReport(rosters + '/' + item.id + '/certified.pdf'))}>Download signed roster PDF</button> :
            recording !== item.id && <button type="button" disabled={busy} onClick={() => setRecording(item.id)}>Record signed roster</button>}
        </div>
        {!item.recordedAt && recording === item.id && <form className="opening-upload" onSubmit={event => {
          event.preventDefault()
          const form = new FormData(event.currentTarget)
          void run(async () => {
            await postForm(rosters + '/' + item.id + '/certify', form)
            setRecording(undefined)
            setPage(await get<RosterPage>(rosters))
            setStatus('Signed roster recorded.')
          })
        }}>
          <p>Upload the final master list PDF with the secretary’s certification and the president’s attestation. Use the names shown on the document. Maximum file size is 5 MB.</p>
          <label className="field">Secretary name<input name="secretary" maxLength={120} required disabled={busy} /></label>
          <label className="field">President name<input name="president" maxLength={120} required disabled={busy} /></label>
          <label className="field">Signed master list PDF<input name="roster" type="file" accept="application/pdf,.pdf" required disabled={busy} /></label>
          <div className="actions"><button type="submit" disabled={busy}>Save signed roster</button>
            <button type="button" className="secondary" disabled={busy} onClick={() => setRecording(undefined)}>Cancel</button></div>
        </form>}
      </div>)}
      {page.nextCursor != null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
        const next = await get<RosterPage>(rosters + '?before=' + page.nextCursor)
        setPage({ ...next, items: [...page.items, ...next.items] })
      })}>Load earlier rosters</button>}
    </section>}
  </>
}
