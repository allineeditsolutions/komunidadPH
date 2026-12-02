import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { describe, get, post } from './api'

type VendorDocument = { name: string; required: boolean; verified: boolean; expiresOn: string | null }
type DocumentItem = VendorDocument & { status: 'Current' | 'Expiring' | 'Expired' | 'Unverified' }
type Vendor = { id: string; name: string; service: string; rating: number | null; active: boolean; eligible: boolean;
  completedJobs: number; revision: number; documents: DocumentItem[] }
type Page = { items: Vendor[]; nextCursor: number | null }
type Draft = { id: string; vendor?: Vendor }
type DocumentDraft = VendorDocument & { key: string }

const date = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeZone: 'UTC' })

export default function Vendors({ tenant, canManage }: { tenant: string; canManage: boolean }) {
  const path = '/associations/' + tenant + '/vendors'
  const [page, setPage] = useState<Page>()
  const [draft, setDraft] = useState<Draft>()
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')

  useEffect(() => {
    let mounted = true
    void get<Page>(path).then(result => { if (mounted) setPage(result) })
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

  function open(next: Draft) {
    setError('')
    setMessage('')
    setDraft(next)
  }

  function save(details: { name: string; service: string; rating: number | null; active: boolean; documents: VendorDocument[] }) {
    if (!draft) return
    void run(async () => {
      await post(draft.vendor ? path + '/' + draft.id : path,
        { ...details, id: draft.id, revision: draft.vendor?.revision ?? 0 }, draft.vendor ? 'PUT' : 'POST')
      setDraft(undefined)
      setMessage('Vendor saved.')
      setPage(await get<Page>(path))
    })
  }

  return <>
    <div className="office-heading"><h1>Vetted vendors</h1>
      <p>Vendors need current, verified required documents to take new maintenance assignments.</p></div>
    <div className="actions">
      {canManage && !draft && <button type="button" disabled={busy || loading} onClick={() => open({ id: crypto.randomUUID() })}>Add vendor</button>}
      <button className="secondary" type="button" disabled={busy || loading} onClick={() => void run(async () => {
        setDraft(undefined)
        setPage(await get<Page>(path))
      })}>Refresh vendors</button>
    </div>
    {error && <p className="message error" role="alert">{error}</p>}
    {message && <p className="message" role="status">{message}</p>}
    {draft && <VendorForm key={draft.id} vendor={draft.vendor} busy={busy} onSave={save} onCancel={() => setDraft(undefined)} />}
    {loading && <p role="status">Loading vendors…</p>}
    {!!page && (page.items.length ? <div className="grid vendor-cards">{page.items.map(vendor => (
      <section className="office-card vendor-card" key={vendor.id} aria-label={vendor.name}>
        <div className="vendor-card-heading"><div>
          <h2>{vendor.name}</h2>
          <small>{vendor.service} · {vendor.completedJobs} completed {vendor.completedJobs === 1 ? 'job' : 'jobs'}
            {vendor.rating != null && ' · Rating ' + vendor.rating.toFixed(1) + ' / 5'}</small>
        </div>
          <span className={'vendor-badge ' + (vendor.eligible ? 'vendor-current' : 'vendor-blocked')}>
            {vendor.eligible ? 'Eligible' : vendor.active ? 'Cannot be assigned' : 'Inactive'}
          </span>
        </div>
        <ul className="invites vendor-documents">
          {vendor.documents.map(document => <li key={document.name}>
            <div>{document.name}<small>{document.required ? 'Required' : 'Optional'}</small></div>
            <span className={'vendor-badge vendor-' + document.status.toLowerCase()}>{documentLabel(document)}</span>
          </li>)}
        </ul>
        {canManage && <button type="button" className="secondary" disabled={busy}
          onClick={() => open({ id: vendor.id, vendor })}>Edit vendor</button>}
      </section>
    ))}</div> : <p className="dashboard-empty maintenance-card">No vendors have been added.</p>)}
    {page?.nextCursor != null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
      const more = await get<Page>(path + '?before=' + page.nextCursor)
      setPage({ ...more, items: [...page.items, ...more.items] })
    })}>Load more vendors</button>}
  </>
}

function documentLabel(document: DocumentItem) {
  if (document.status === 'Unverified') return 'Unverified'
  if (!document.expiresOn) return 'No expiry'
  const when = date.format(new Date(document.expiresOn + 'T00:00:00Z'))
  return (document.status === 'Expired' ? 'Expired ' : 'Expires ') + when
}

function VendorForm({ vendor, busy, onSave, onCancel }: { vendor?: Vendor; busy: boolean; onCancel: () => void;
  onSave: (details: { name: string; service: string; rating: number | null; active: boolean; documents: VendorDocument[] }) => void }) {
  const heading = useRef<HTMLHeadingElement>(null)
  const newDocument = (): DocumentDraft => ({ key: crypto.randomUUID(), name: '', required: true, verified: false, expiresOn: null })
  const [documents, setDocuments] = useState<DocumentDraft[]>(() =>
    vendor?.documents.map(({ name, required, verified, expiresOn }) => ({ key: crypto.randomUUID(), name, required, verified, expiresOn }))
      ?? [newDocument()])
  useEffect(() => { heading.current?.focus() }, [])
  const patch = (key: string, changes: Partial<VendorDocument>) =>
    setDocuments(current => current.map(document => document.key === key ? { ...document, ...changes } : document))

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const values = new FormData(event.currentTarget)
    const rating = String(values.get('rating'))
    onSave({ name: String(values.get('name')), service: String(values.get('service')), rating: rating ? Number(rating) : null,
      active: values.has('active'), documents: documents.map(({ name, required, verified, expiresOn }) => ({ name, required, verified, expiresOn })) })
  }

  return <section className="office-card maintenance-card" aria-label={vendor ? 'Edit vendor' : 'Add vendor'}>
    <h2 ref={heading} tabIndex={-1}>{vendor ? 'Edit vendor' : 'Add vendor'}</h2>
    <form onSubmit={submit}>
      <div className="grid">
        <label className="field">Business name<input name="name" required maxLength={160} defaultValue={vendor?.name} /></label>
        <label className="field">Service<input name="service" required maxLength={120} defaultValue={vendor?.service} /></label>
        <label className="field">Rating out of 5 (optional)<input name="rating" type="number" min={1} max={5} step={0.1}
          defaultValue={vendor?.rating ?? ''} /></label>
        <label className="check"><input name="active" type="checkbox" defaultChecked={vendor?.active ?? true} /> Active vendor</label>
      </div>
      <fieldset className="vendor-document-editor">
        <legend>Documents</legend>
        <p>Add the documents this association requires for the vendor’s work.</p>
        {documents.map(document => <div className="vendor-document-row" key={document.key}>
          <div className="grid">
            <label className="field">Document name<input required maxLength={120} value={document.name}
              onChange={event => patch(document.key, { name: event.target.value })} /></label>
            <label className="field">Expiry date (optional)<input type="date" min="1900-01-01" max="9998-12-31"
              value={document.expiresOn ?? ''} onChange={event => patch(document.key, { expiresOn: event.target.value || null })} /></label>
          </div>
          <div className="actions">
            <label className="check"><input type="checkbox" checked={document.required}
              onChange={event => patch(document.key, { required: event.target.checked })} /> Required</label>
            <label className="check"><input type="checkbox" checked={document.verified}
              onChange={event => patch(document.key, { verified: event.target.checked })} /> Verified</label>
            {documents.length > 1 && <button type="button" className="secondary" disabled={busy}
              onClick={() => setDocuments(current => current.filter(item => item.key !== document.key))}>Remove document</button>}
          </div>
        </div>)}
        <button className="secondary" type="button" disabled={busy || documents.length >= 12}
          onClick={() => setDocuments(current => [...current, newDocument()])}>Add document</button>
      </fieldset>
      <div className="actions">
        <button disabled={busy}>Save vendor</button>
        <button className="secondary" type="button" disabled={busy} onClick={onCancel}>Cancel</button>
      </div>
    </form>
  </section>
}
