import { useEffect, useRef, useState } from 'react'
import { describe, get, post, projectPath } from './api'

type Pending = { id: string; username: string; expiresAt: string }
type SoldUnit = { unitId: string; code: string; hasOwnerAccess: boolean; pending: Pending | null }
type Directory = { items: SoldUnit[]; nextCursor: number | null; canEmail: boolean }
type Issued = { id: string; tenantId: string; expiresAt: string; token?: string; delivery?: 'submitted' | 'unconfirmed' }
const date = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' })

export function DeveloperBuyerInvitations({ projects, onClose }: {
  projects: { tenantId: string; name: string }[]; onClose: () => void
}) {
  const dialog = useRef<HTMLDialogElement>(null)
  const [project, setProject] = useState('')
  const [directory, setDirectory] = useState<Directory>()
  const [unit, setUnit] = useState('')
  const [search, setSearch] = useState('')
  const [activeQuery, setActiveQuery] = useState('')
  const [loading, setLoading] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')
  const [issued, setIssued] = useState<{ receipt: Issued; code: string; username: string }>()
  const [canceling, setCanceling] = useState('')
  const path = projectPath(project) + '/buyer-invitations'
  const link = issued?.receipt.token
    ? location.origin + '/onboarding/#tenant=' + issued.receipt.tenantId + '&invite=' + issued.receipt.id + '&token=' + issued.receipt.token
    : undefined

  useEffect(() => { dialog.current?.showModal() }, [])
  useEffect(() => {
    if (!project) return
    let mounted = true
    setLoading(true)
    void get<Directory>(path).then(value => { if (mounted) setDirectory(value) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
      .finally(() => { if (mounted) setLoading(false) })
    return () => { mounted = false }
  }, [project, path])

  async function refresh(query: string, after = 0) {
    const result = await get<Directory>(path + '?' + new URLSearchParams({ search: query, after: String(after) }))
    setDirectory(current => after && current ? { ...result, items: [...current.items, ...result.items] } : result)
    setActiveQuery(query)
  }

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setStatus('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  const eligible = directory?.items.filter(item => !item.pending && !item.hasOwnerAccess) ?? []
  const pending = directory?.items.filter(item => item.pending) ?? []
  return <dialog ref={dialog} className="office-card project-dialog" aria-labelledby="developer-buyer-title"
    onCancel={event => { event.preventDefault(); if (!busy) onClose() }}>
    <h2 id="developer-buyer-title">Invite new buyers</h2>
    <label className="field"><span>Project</span>
      <select aria-label="Project" value={project} disabled={busy} onChange={event => {
        setProject(event.target.value); setDirectory(undefined); setUnit(''); setSearch(''); setActiveQuery('')
        setLoading(Boolean(event.target.value))
        setError(''); setStatus(''); setIssued(undefined); setCanceling('')
      }}>
        <option value="">Choose a project</option>
        {projects.map(row => <option key={row.tenantId} value={row.tenantId}>{row.name}</option>)}
      </select>
    </label>
    {loading && <p role="status">Loading sold units…</p>}
    {error && <p className="message error" role="alert">{error}</p>}
    {status && <p className="message" role="status">{status}</p>}
    {issued && <section className="buyer-invite-detail" aria-label="Buyer invitation receipt">
      <h3>Unit {issued.code}</h3>
      <p>Buyer account {issued.username}</p>
      <p>Expires {date.format(new Date(issued.receipt.expiresAt))}</p>
      {link && <><label className="field">Private invitation link<input value={link} readOnly /></label>
        <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
          await navigator.clipboard.writeText(link); setStatus('Link copied.')
        })}>Copy link</button></>}
    </section>}
    {directory && <div className="buyer-invite-detail">
      <form className="unit-toolbar" onSubmit={event => {
        event.preventDefault(); setUnit(''); setCanceling(''); void run(() => refresh(search))
      }}>
        <label className="field">Find a sold unit<input type="search" value={search} maxLength={80} disabled={busy}
          onChange={event => setSearch(event.target.value)} /></label>
        <button className="secondary" disabled={busy}>Search</button>
      </form>
      {eligible.length === 0 ? <p>{activeQuery ? 'No available sold units match this search.' : 'No available sold units in this list.'}</p> :
        <form onSubmit={event => {
          event.preventDefault()
          const selected = eligible.find(item => item.unitId === unit)
          if (!selected) return
          const fields = new FormData(event.currentTarget)
          const username = String(fields.get('username') ?? '')
          void run(async () => {
            const receipt = await post<Issued>(path, { unitId: unit, username,
              email: String(fields.get('email') ?? '').trim() || null })
            setIssued({ receipt, code: selected.code, username })
            setUnit('')
            setStatus(receipt.delivery === 'submitted' ? 'Invitation submitted by email.'
              : receipt.delivery === 'unconfirmed' ? 'Email delivery is unconfirmed. Share the private link directly.' : 'Private invitation link created.')
            await refresh(activeQuery)
          })
        }}>
          <label className="field"><span>Sold unit</span><select aria-label="Sold unit" value={unit} disabled={busy} required onChange={event => setUnit(event.target.value)}>
            <option value="">Choose a unit</option>
            {eligible.map(item => <option key={item.unitId} value={item.unitId}>{item.code}</option>)}
          </select></label>
          <label className="field">Buyer account username<input name="username" minLength={3} maxLength={64} required disabled={busy} /></label>
          {directory.canEmail && <label className="field">Buyer email (optional)
            <input name="email" type="email" maxLength={254} disabled={busy} />
            <small>Leave blank to copy a private link.</small></label>}
          <button type="submit" disabled={busy || !unit}>Create buyer invitation</button>
        </form>}
      {pending.length > 0 && <section aria-label="Pending buyer invitations" className="buyer-invite-detail">
        <h3>Pending invitations</h3>
        <ul className="invites">{pending.map(({ code, pending: invitation }) => invitation && <li key={invitation.id}>
          <div><strong>{code}</strong><small>{invitation.username}</small>
            <small>Expires {date.format(new Date(invitation.expiresAt))}</small></div>
          {canceling === invitation.id ? <div className="actions">
            <button className="secondary" type="button" disabled={busy} onClick={() => void run(async () => {
              await post('/associations/' + project + '/invitations/' + invitation.id + '/revoke', {})
              setCanceling('')
              if (issued?.receipt.id === invitation.id) setIssued(undefined)
              setStatus('Buyer invitation canceled.')
              await refresh(activeQuery)
            })}>Confirm cancellation</button>
            <button className="secondary" type="button" disabled={busy} onClick={() => setCanceling('')}>Keep invitation</button>
          </div> : <button className="secondary" type="button" disabled={busy} aria-label={'Cancel invitation for ' + code}
            onClick={() => setCanceling(invitation.id)}>Cancel invitation</button>}
        </li>)}</ul>
      </section>}
      {directory.nextCursor != null && <button type="button" className="secondary" disabled={busy}
        onClick={() => void run(() => refresh(activeQuery, directory.nextCursor!))}>Show more sold units</button>}
    </div>}
    <div className="actions buyer-invite-detail"><button type="button" className="secondary" disabled={busy} onClick={onClose}>Close</button></div>
  </dialog>
}
