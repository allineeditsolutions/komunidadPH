import { useEffect, useRef, useState } from 'react'
import { ApiError, describe, downloadAttachment, get, post, readBase64 } from './api'

type Status = 'New' | 'InProgress' | 'Resolved'
type Item = { id: string; unitCode: string; category: string; title: string; details: string | null; requestedAt: string;
  status: Status; assigneeId: string | null; assigneeName: string | null; hasPhoto: boolean; revision: number; vendorId: string | null }
type Choice = { id: string; label: string }
type Page = { items: Item[]; nextCursor: number | null; units: Choice[]; staff: Choice[]; vendors: Choice[] }
const categories = ['Streetlights', 'Drainage', 'Roads', 'Grounds', 'Security']
const statuses: Record<Status, string> = { New: 'New', InProgress: 'In progress', Resolved: 'Resolved' }
const filed = new Intl.DateTimeFormat(undefined, { timeZone: 'Asia/Manila', dateStyle: 'medium' })

export function MaintenanceRequests({ tenant, review = false }: { tenant: string; review?: boolean }) {
  const path = '/associations/' + tenant + '/maintenance' + (review ? '/review' : '')
  const [page, setPage] = useState<Page>()
  const [draft, setDraft] = useState<string>()
  const [selected, setSelected] = useState<Item>()
  const [openOnly, setOpenOnly] = useState(true)
  const [busy, setBusy] = useState(false)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const detailsHeading = useRef<HTMLHeadingElement>(null)
  const list = path + (review ? '?openOnly=' + openOnly : '')

  useEffect(() => {
    let mounted = true
    setLoading(true)
    setError('')
    void get<Page>(list).then(result => { if (mounted) setPage(result) })
      .catch(cause => { if (mounted) { setError(describe(cause)); setPage(undefined) } })
      .finally(() => { if (mounted) setLoading(false) })
    return () => { mounted = false }
  }, [list])

  useEffect(() => { if (selected) detailsHeading.current?.focus() }, [selected])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setMessage('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }
  async function refresh() {
    setPage(await get<Page>(list))
  }

  const photoButton = (item: Item) => item.hasPhoto && <button type="button" className="secondary" disabled={busy}
    onClick={() => void run(() => downloadAttachment(path + '/' + item.id + '/photo'))}>Download photo</button>

  return <>
    <div className="office-heading"><h1>Maintenance requests</h1>
      <p>{review ? 'Review requests, assign staff, and update progress.' : 'Report an issue and track its progress.'}</p>
    </div>
    <div className="actions">
      {review && <label className="check"><input type="checkbox" checked={openOnly} disabled={busy}
        onChange={event => { setSelected(undefined); setOpenOnly(event.target.checked) }} /> Open requests only</label>}
      {!review && !!page?.units.length && !draft &&
        <button type="button" onClick={() => setDraft(crypto.randomUUID())}>New request</button>}
      <button type="button" className="secondary" disabled={busy || loading} onClick={() => void run(async () => {
        setSelected(undefined)
        await refresh()
      })}>Refresh requests</button>
    </div>
    {!review && page?.units.length === 0 && <p>Ask the association office to link your unit before filing a request.</p>}
    {error && <p className="message error" role="alert">{error}</p>}
    {message && <p className="message" role="status">{message}</p>}
    {draft && page && <section className="office-card maintenance-card">
      <h2>New request</h2>
      <form onSubmit={event => {
        event.preventDefault()
        const form = new FormData(event.currentTarget)
        void run(async () => {
          const photo = form.get('photo')
          if (photo instanceof File && photo.name && (photo.size === 0 || photo.size > 2 * 1024 * 1024)) {
            throw new ApiError(400, 'maintenance.invalid_photo')
          }
          await post(path, { id: draft, unitId: form.get('unitId'), category: form.get('category'),
            title: form.get('title'), details: form.get('details'),
            photo: photo instanceof File && photo.name ? await readBase64(photo) : null })
          setDraft(undefined)
          setMessage('Request sent to the association office.')
          await refresh()
        })
      }}>
        <label className="field">What needs fixing?<input name="title" required maxLength={140} /></label>
        <div className="grid">
          <label className="field">From unit<select name="unitId" required>
            {page.units.map(unit => <option key={unit.id} value={unit.id}>{unit.label}</option>)}
          </select></label>
          <label className="field">Category<select name="category" required defaultValue="">
            <option value="" disabled>Choose a category</option>
            {categories.map(category => <option key={category}>{category}</option>)}
          </select></label>
        </div>
        <label className="field">Details (optional)<textarea name="details" maxLength={1000} rows={3} /></label>
        <label className="field">Photo (optional, JPEG or PNG up to 2 MB)
          <input type="file" name="photo" accept="image/jpeg,image/png" />
        </label>
        <div className="actions"><button disabled={busy}>Send request</button>
          <button className="secondary" type="button" disabled={busy} onClick={() => setDraft(undefined)}>Cancel</button></div>
      </form>
    </section>}
    {loading && <p role="status">Loading maintenance requests…</p>}
    {!loading && page && <section className="office-card maintenance-card" aria-label={review ? 'Maintenance queue' : 'My requests'}>
      {!review && <h2>My requests</h2>}
      {page.items.length === 0 ? <p className="dashboard-empty">
        {review && openOnly ? 'No open maintenance requests.' : 'No maintenance requests to show.'}
      </p> : review ? <div className="audit-table-wrap" tabIndex={0} role="region" aria-label="Maintenance requests table">
        <table className="audit-table"><thead><tr>
          <th scope="col">Filed</th><th scope="col">Request</th><th scope="col">From</th>
          <th scope="col">Assigned to</th><th scope="col">Status</th>
        </tr></thead><tbody>
          {page.items.map(item => <tr key={item.id}>
            <td><time dateTime={item.requestedAt}>{filed.format(new Date(item.requestedAt))}</time></td>
            <td><button type="button" className="secondary maintenance-item-button" disabled={busy}
              onClick={() => setSelected(item)}>{item.title}</button><small>{item.category}</small></td>
            <td>{item.unitCode}</td><td>{item.assigneeName ?? 'Unassigned'}</td>
            <td><MaintenanceBadge status={item.status} /></td>
          </tr>)}
        </tbody></table>
      </div> : <ul className="invites maintenance-list">
        {page.items.map(item => <li key={item.id}><div>
          <strong>{item.title}</strong><small>{item.category} · {item.unitCode} · {filed.format(new Date(item.requestedAt))}</small>
          <small>{item.assigneeName ?? 'Unassigned'}</small>
          {item.details && <p>{item.details}</p>}
          {photoButton(item)}
        </div><MaintenanceBadge status={item.status} /></li>)}
      </ul>}
      {page.nextCursor != null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
        const more = await get<Page>(list + (review ? '&' : '?') + 'before=' + page.nextCursor)
        setPage({ ...more, items: [...page.items, ...more.items] })
      })}>Load more requests</button>}
    </section>}
    {selected && page && <section key={selected.id + ':' + selected.revision} className="office-card maintenance-card" aria-label="Request details">
      <h2 ref={detailsHeading} tabIndex={-1}>{selected.title}</h2>
      <p>{selected.category} · {selected.unitCode} · <MaintenanceBadge status={selected.status} /></p>
      {selected.details && <p className="maintenance-details">{selected.details}</p>}
      {photoButton(selected)}
      {selected.status !== 'Resolved' && <form className="maintenance-update" onSubmit={event => {
        event.preventDefault()
        const form = new FormData(event.currentTarget)
        void run(async () => {
          const [kind, id] = String(form.get('assignee') ?? '').split(':')
          await post(path + '/' + selected.id, { status: form.get('status'), assigneeId: kind === 'staff' ? id : null,
            vendorId: kind === 'vendor' ? id : null,
            revision: selected.revision })
          setSelected(undefined)
          setMessage('Request updated.')
          await refresh()
        })
      }}>
        <div className="grid">
          <label className="field">Assigned to<select name="assignee" defaultValue={selected.vendorId ? 'vendor:' + selected.vendorId
            : selected.assigneeId ? 'staff:' + selected.assigneeId : ''}>
            <option value="">Unassigned</option>
            {selected.assigneeId && !page.staff.some(account => account.id === selected.assigneeId) &&
              <option value={'staff:' + selected.assigneeId}>{selected.assigneeName} (inactive staff)</option>}
            {selected.vendorId && !page.vendors.some(vendor => vendor.id === selected.vendorId) &&
              <option value={'vendor:' + selected.vendorId}>{selected.assigneeName} (ineligible for new work)</option>}
            {page.staff.length > 0 && <optgroup label="Staff">
              {page.staff.map(account => <option key={account.id} value={'staff:' + account.id}>{account.label}</option>)}
            </optgroup>}
            {page.vendors.length > 0 && <optgroup label="Eligible vendors">
              {page.vendors.map(vendor => <option key={vendor.id} value={'vendor:' + vendor.id}>{vendor.label}</option>)}
            </optgroup>}
          </select></label>
          <label className="field">Status<select name="status" defaultValue={selected.status}>
            <option value={selected.status}>{statuses[selected.status]}</option>
            {selected.status === 'New' ? <option value="InProgress">In progress</option> : <option value="Resolved">Resolved</option>}
          </select></label>
        </div>
        <button disabled={busy}>Save changes</button>
      </form>}
      <button type="button" className="secondary" disabled={busy} onClick={() => setSelected(undefined)}>Close details</button>
    </section>}
  </>
}

function MaintenanceBadge({ status }: { status: Status }) {
  return <span className={'maintenance-status maintenance-' + status}>{statuses[status]}</span>
}
