import { useEffect, useRef, useState } from 'react'
import { describe, get, post } from './api'
import { UnitProperty } from './UnitProperty'
import { UnitWorkbook } from './UnitWorkbook'
import { UnitBillingInputs } from './UnitBillingInputs'
import { UnitStatement } from './UnitStatement'

type Unit = { id: string; code: string }
type Grant = { id: string; userId: string; role: string; endsAt: string | null; revokedAt: string | null }
type Page<T> = { items: T[]; nextCursor: number | null }
type Member = { userId: string; role: string; startsAt: string; endsAt: string | null; isRevoked: boolean }
const roles = ['Owner', 'Resident', 'AuthorizedRepresentative']
const title = (value: string) => value.replace(/([a-z])([A-Z])/g, '$1 $2')

export function Units({ tenant, associationType, canOfferPlan, onImport }: {
  tenant: string; associationType: string; canOfferPlan: boolean; onImport?: () => void
}) {
  const base = '/associations/' + tenant
  const endpoint = base + '/units'
  const [units, setUnits] = useState<Page<Unit>>()
  const [members, setMembers] = useState<Page<Member>>()
  const [selected, setSelected] = useState<Unit>()
  const [grants, setGrants] = useState<Page<Grant>>()
  const [person, setPerson] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')
  const [search, setSearch] = useState('')
  const drawer = useRef<HTMLDialogElement>(null)
  const opener = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    if (selected) drawer.current?.showModal()
  }, [selected])

  useEffect(() => {
    let mounted = true
    void Promise.all([get<Page<Unit>>(endpoint), get<Page<Member>>(base + '/memberships')]).then(([units, members]) => {
      if (mounted) { setUnits(units); setMembers(members) }
    }).catch(error => { if (mounted) setError(describe(error)) })
    return () => { mounted = false }
  }, [endpoint, base])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setStatus('')
    try { await action() } catch (error) { setError(describe(error)) } finally { setBusy(false) }
  }

  const grantUrl = selected ? endpoint + '/' + selected.id + '/grants' : ''
  const visibleUnits = units?.items.filter(unit => unit.code.toLowerCase().includes(search.trim().toLowerCase()))

  return <>
    <div className="office-heading"><h1>Units and members</h1><p>Open a unit to manage its property details, ownership, and member access.</p></div>
    {onImport && <button type="button" className="secondary review-refresh" onClick={onImport}>Import opening balances from Excel</button>}
    <UnitWorkbook unitsPath={endpoint} onImported={async () => setUnits(await get<Page<Unit>>(endpoint))} />
    {!units && !error && <p role="status">Loading units…</p>}
    {units && <>
      <form className="unit-create" onSubmit={event => {
        event.preventDefault()
        const form = event.currentTarget
        opener.current = form.querySelector('button')
        const code = new FormData(form).get('code')
        void run(async () => {
          const created = await post<Unit>(endpoint, { code })
          form.reset()
          setSelected(created)
          setGrants({ items: [], nextCursor: null })
          setPerson('')
          setUnits(await get<Page<Unit>>(endpoint))
          setStatus('Unit created.')
        })
      }}>
        <label className="field">Unit code<input name="code" maxLength={64} required /></label>
        <button disabled={busy}>Create unit</button>
      </form>
      <div className="unit-toolbar">
        <label className="field">Search units<input type="search" placeholder="Unit code" value={search} onChange={event => setSearch(event.target.value)} /></label>
        <small>{visibleUnits?.length} shown{units.nextCursor != null && ' on loaded pages'}</small>
      </div>
      {visibleUnits?.length ? <table className="unit-table">
        <thead><tr><th scope="col">Unit</th><th scope="col">Access</th></tr></thead>
        <tbody>{visibleUnits.map(unit => <tr key={unit.id}>
          <th scope="row">{unit.code}</th>
          <td><button type="button" className="secondary" aria-label={`Manage access for ${unit.code}`} disabled={busy}
            onClick={event => {
              opener.current = event.currentTarget
              void run(async () => {
                const details = await get<Page<Grant>>(endpoint + '/' + unit.id + '/grants')
                setGrants(details)
                setPerson('')
                setSelected(unit)
              })
            }}>Manage access</button></td>
        </tr>)}</tbody>
      </table> : <p>{units.items.length === 0 ? 'No units yet.' : 'No matching units on the loaded pages.'}</p>}
      {units.nextCursor !== null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
        const next = await get<Page<Unit>>(endpoint + '?after=' + units.nextCursor)
        setUnits({ ...next, items: [...units.items, ...next.items] })
      })}>Load more units</button>}
    </>}
    {selected && grants && members && <dialog ref={drawer} className="unit-drawer" aria-labelledby="unit-drawer-title"
      onCancel={event => { if (busy) event.preventDefault() }}
      onClose={() => {
        setSelected(undefined)
        setError('')
        setStatus('')
        opener.current?.focus()
      }}>
      <div className="unit-drawer-head">
        <h2 id="unit-drawer-title">Access for {selected.code}</h2>
        <button type="button" className="secondary" disabled={busy} onClick={() => drawer.current?.close()}>Close</button>
      </div>
      <UnitProperty key={selected.id} unitsPath={endpoint} unitId={selected.id} associationType={associationType} grants={grants.items} />
      <UnitBillingInputs key={'billing-' + selected.id} unitPath={endpoint + '/' + selected.id} />
      <UnitStatement key={'statement-' + selected.id} unitPath={endpoint + '/' + selected.id} collapsed canOfferPlan={canOfferPlan} />
      <h3>Member access grants</h3>
      <form key={selected.id} onSubmit={event => {
        event.preventDefault()
        const fields = new FormData(event.currentTarget)
        const end = String(fields.get('endsAt') ?? '')
        const [userId, role] = person.split(':')
        void run(async () => {
          await post(grantUrl, { userId, role, endsAt: end ? new Date(end).toISOString() : null })
          setGrants(await get<Page<Grant>>(grantUrl))
          setStatus('Unit access granted.')
        })
      }}>
        <div className="field">
          <label htmlFor="grant-member">Member and role</label>
          <select id="grant-member" required value={person} onChange={event => setPerson(event.target.value)}>
            <option value="" disabled>Select a member</option>
            {members.items.filter(x => roles.includes(x.role) && !x.isRevoked &&
              new Date(x.startsAt).getTime() <= Date.now() && (!x.endsAt || new Date(x.endsAt).getTime() > Date.now()))
              .map(x => <option key={x.userId + x.role} value={x.userId + ':' + x.role}>{title(x.role)} · {x.userId}</option>)}
          </select>
        </div>
        {members.nextCursor !== null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
          const next = await get<Page<Member>>(base + '/memberships?after=' + members.nextCursor)
          setMembers({ ...next, items: [...members.items, ...next.items] })
        })}>Load more members</button>}
        <label className="field">Access ends (local time)
          <input name="endsAt" type="datetime-local" required={!!person && !person.endsWith(':Owner')} />
        </label>
        <button disabled={busy}>Grant unit access</button>
      </form>
      {grants.items.length === 0 ? <p className="message">No grants for this unit.</p> : <ul className="invites message">
        {grants.items.map(grant => {
          const current = !grant.revokedAt && (!grant.endsAt || new Date(grant.endsAt).getTime() > Date.now())
          return <li key={grant.id}><div>
            <strong>{title(grant.role)}</strong>
            <small>{grant.userId}</small>
            <small>{grant.revokedAt ? 'Revoked' : current ? 'Active' : 'Expired'}</small>
          </div>{current && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
            await post(grantUrl + '/' + grant.id + '/revoke', {})
            setGrants(await get<Page<Grant>>(grantUrl))
            setStatus('Unit access revoked.')
          })}>Revoke access</button>}</li>
        })}
      </ul>}
      {grants.nextCursor !== null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
        const next = await get<Page<Grant>>(grantUrl + '?after=' + grants.nextCursor)
        setGrants({ ...next, items: [...grants.items, ...next.items] })
      })}>Load more grants</button>}
      {error && <p className="message error" role="alert">{error}</p>}
      {status && <p className="message" role="status">{status}</p>}
    </dialog>}
    {!selected && error && <p className="message error" role="alert">{error}</p>}
  </>
}
