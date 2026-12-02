import { useState } from 'react'
import { describe, downloadReport, get, postForm } from './api'

type PackageItem = { id: string; preparedAt: string; hasCertification: boolean; hasAuditReport: boolean }
type PackagePage = { isCurrent: boolean; items: PackageItem[]; nextCursor: number | null }
const date = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Manila' })

export function AnnualStatementPackage({ path, canPrepare }: { path: string; canPrepare: boolean }) {
  const [opened, setOpened] = useState(false)
  const [page, setPage] = useState<PackagePage>()
  const [draft, setDraft] = useState<string>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setMessage('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  return <div className="review-panel">
    <button type="button" className="secondary" disabled={busy} aria-expanded={opened} onClick={() => {
      setOpened(!opened)
      if (!opened) void run(async () => setPage(await get<PackagePage>(path)))
    }}>Annual statement package</button>
    {opened && <section aria-label="Annual statement package">
      {busy && !page && <p role="status">Loading annual statement packages…</p>}
      {error && <p className="message error" role="alert">{error}</p>}
      {message && <p className="message" role="status">{message}</p>}
      {page && <>
        <p>The ZIP includes the verified financial statement, the signed fund reconciliation, and the expense summary.</p>
        {!page.isCurrent && <p className="message">This reconciliation is archived. Download earlier packages here.</p>}
        {canPrepare && page.isCurrent && (draft ? <form className="opening-upload" onSubmit={event => {
          event.preventDefault()
          const form = new FormData(event.currentTarget)
          form.set('packageId', draft)
          for (const name of ['certification', 'auditReport']) {
            const file = form.get(name)
            if (file instanceof File && file.name === '') form.delete(name)
          }
          void run(async () => {
            await postForm(path, form)
            setDraft(undefined)
            setPage(await get<PackagePage>(path))
            setMessage('Annual statement package saved.')
          })
        }}>
          <p>Use the signed statement. Add separate certification, attestation, and audit documents where applicable. PDF files can be up to 5 MB each.</p>
          <label className="field">Verified financial statement PDF<input name="statement" type="file" accept="application/pdf,.pdf" required disabled={busy} /></label>
          <label className="field">Separate certification and attestation PDF<input name="certification" type="file" accept="application/pdf,.pdf" disabled={busy} /></label>
          <label className="field">Separate external audit report PDF<input name="auditReport" type="file" accept="application/pdf,.pdf" disabled={busy} /></label>
          <div className="actions"><button type="submit" disabled={busy}>Save statement package</button>
            <button type="button" className="secondary" disabled={busy} onClick={() => setDraft(undefined)}>Cancel</button></div>
        </form> : <button type="button" disabled={busy} onClick={() => setDraft(crypto.randomUUID())}>Prepare statement package</button>)}
        {page.items.length === 0 ? <p>No statement packages for this reconciliation.</p> : <ul className="invites">
          {page.items.map(item => <li key={item.id}>
            <div><strong>Prepared {date.format(new Date(item.preparedAt))} PH</strong>
              <small>{['Verified statement', item.hasCertification && 'Certification and attestation', item.hasAuditReport && 'External audit report'].filter(Boolean).join(' · ')}</small></div>
            <button type="button" className="secondary" disabled={busy}
              onClick={() => void run(() => downloadReport(path + '/' + item.id + '/download'))}>Download package ZIP</button>
          </li>)}
        </ul>}
        {page.nextCursor != null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
          const next = await get<PackagePage>(path + '?before=' + page.nextCursor)
          setPage({ ...next, items: [...page.items, ...next.items] })
        })}>Load earlier packages</button>}
      </>}
    </section>}
  </div>
}
