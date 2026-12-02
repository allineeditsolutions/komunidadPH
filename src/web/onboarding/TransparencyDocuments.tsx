import { useEffect, useState } from 'react'
import { ApiError, describe, downloadAttachment, get, post, readBase64 } from './api'

type DocumentItem = { id: string; title: string; category: string; publishedAt: string }
type DocumentPage = { items: DocumentItem[]; nextCursor: number | null }
const categories = { FinancialStatement: 'Financial statement', Budget: 'Budget', Bylaws: 'By-laws', Other: 'Other association document' }
const publishedDate = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeZone: 'Asia/Manila' })

export function TransparencyDocuments({ tenant, canPublish }: { tenant: string; canPublish: boolean }) {
  const path = '/associations/' + tenant + '/transparency/documents'
  const [page, setPage] = useState<DocumentPage>()
  const [reload, setReload] = useState(0)
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [newId, setNewId] = useState<string>()
  const [withdrawing, setWithdrawing] = useState<string>()
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')

  useEffect(() => {
    let active = true
    setLoading(true)
    void get<DocumentPage>(path).then(value => { if (active) setPage(value) })
      .catch(cause => { if (active) setError(describe(cause)) })
      .finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [path, reload])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setStatus('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  return <section className="office-card transparency-documents" aria-label="Published association documents">
    <div className="dashboard-row transparency-documents-heading">
      <h2>Documents</h2>
      {canPublish && !newId && <button type="button" disabled={busy || loading}
        onClick={() => setNewId(crypto.randomUUID())}>Publish document</button>}
    </div>
    {canPublish && newId && <form className="transparency-document-form" onSubmit={event => {
      event.preventDefault()
      const values = new FormData(event.currentTarget)
      void run(async () => {
        const file = values.get('pdf')
        if (!(file instanceof File) || file.size < 12 || file.size > 5 * 1024 * 1024) {
          throw new ApiError(400, 'transparency.invalid_pdf')
        }
        await post(path, { id: newId, title: values.get('title'), category: values.get('category'),
          pdf: await readBase64(file), confirmed: values.has('confirmed') })
        setNewId(undefined)
        setStatus('Document published.')
        setReload(value => value + 1)
      })
    }}>
      <label className="field">Document title<input name="title" maxLength={160} required /></label>
      <div className="field">
        <label htmlFor="transparency-document-category">Category</label>
        <select id="transparency-document-category" name="category" defaultValue="FinancialStatement">
          {Object.entries(categories).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
        </select>
      </div>
      <label className="field">PDF file (up to 5 MB)<input name="pdf" type="file" accept="application/pdf,.pdf" required /></label>
      <label className="check"><input name="confirmed" type="checkbox" required />
        I confirm the board approved this copy for the Transparency page.</label>
      <div className="actions">
        <button type="submit" disabled={busy}>Publish PDF</button>
        <button type="button" className="secondary" disabled={busy} onClick={() => setNewId(undefined)}>Cancel</button>
      </div>
    </form>}
    {status && <p className="message" role="status">{status}</p>}
    {error && <p className="message error" role="alert">{error}</p>}
    {loading ? <p role="status">Loading published documents…</p> : page?.items.length === 0 ?
      <p className="dashboard-empty">No documents have been published yet.</p> : page && <ul className="compliance-list" role="list">
        {page.items.map(item => <li key={item.id}>
          <div><strong>{item.title}</strong><small>{categories[item.category as keyof typeof categories]} · Published {publishedDate.format(new Date(item.publishedAt))}</small></div>
          <button type="button" className="secondary" disabled={busy} aria-label={'Download PDF for ' + item.title}
            onClick={() => void run(() => downloadAttachment(path + '/' + item.id + '/pdf'))}>Download PDF</button>
          {canPublish && <div className="actions">
            {withdrawing === item.id ? <>
              <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
                await post(path + '/' + item.id + '/withdraw', {})
                setWithdrawing(undefined)
                setStatus('Document withdrawn.')
                setReload(value => value + 1)
              })}>Confirm withdrawal</button>
              <button type="button" className="secondary" disabled={busy} onClick={() => setWithdrawing(undefined)}>Cancel</button>
            </> : <button type="button" className="secondary" disabled={busy}
              aria-label={'Withdraw ' + item.title} onClick={() => setWithdrawing(item.id)}>Withdraw</button>}
          </div>}
        </li>)}
      </ul>}
    {!loading && page?.nextCursor != null && <button type="button" className="secondary" disabled={busy}
      onClick={() => void run(async () => {
        const next = await get<DocumentPage>(path + '?before=' + page.nextCursor)
        setPage({ ...next, items: [...page.items, ...next.items] })
      })}>Load more documents</button>}
  </section>
}
