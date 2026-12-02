import { useEffect, useState } from 'react'
import { describe, get, post } from './api'

type Space = { id: string; code: string; kind: string; areaSqm: number | null; rateClass: string | null; active: boolean }
type BillingInputs = { duesClass: string | null; shareWeight: number | null;
  spaces: { items: Space[]; nextCursor: number | null } }
const kinds = ['Parking', 'Storage', 'Other']

function numberField(data: FormData, field: string) {
  const value = data.get(field)
  return value ? Number(value) : null
}

export function UnitBillingInputs({ unitPath }: { unitPath: string }) {
  const [opened, setOpened] = useState(false)
  return <details className="unit-billing" onToggle={event => { if (event.currentTarget.open) setOpened(true) }}>
    <summary>Billing inputs and spaces</summary>
    {opened && <BillingFields unitPath={unitPath} />}
  </details>
}

function BillingFields({ unitPath }: { unitPath: string }) {
  const path = unitPath + '/billing-inputs'
  const [inputs, setInputs] = useState<BillingInputs>()
  const [editing, setEditing] = useState<Space>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')

  useEffect(() => {
    let alive = true
    void get<BillingInputs>(path).then(result => { if (alive) setInputs(result) })
      .catch(cause => { if (alive) setError(describe(cause)) })
    return () => { alive = false }
  }, [path])

  async function run(action: () => Promise<void>, success = '') {
    setBusy(true)
    setStatus('')
    setError('')
    try {
      await action()
      setStatus(success)
    } catch (cause) {
      setError(describe(cause))
    } finally {
      setBusy(false)
    }
  }

  return <>
    {!inputs && !error && <p role="status">Loading billing inputs…</p>}
    {inputs && <>
      <p>Set the unit’s area in Property details.</p>
      <form key={`${inputs.duesClass}:${inputs.shareWeight}`} onSubmit={event => {
        event.preventDefault()
        const data = new FormData(event.currentTarget)
        void run(async () => {
          await post(path, { duesClass: data.get('duesClass') || null, shareWeight: numberField(data, 'shareWeight') }, 'PUT')
          setInputs(await get<BillingInputs>(path))
        }, 'Billing inputs saved.')
      }}>
        <label className="field">Dues class<input name="duesClass" maxLength={64} defaultValue={inputs.duesClass ?? ''} /></label>
        <label className="field">Share weight<input name="shareWeight" type="number" min="0.0001" max="9999999999.9999"
          step="0.0001" defaultValue={inputs.shareWeight ?? ''} /></label>
        <button disabled={busy}>Save billing inputs</button>
      </form>
      <h3>Billable spaces</h3>
      {inputs.spaces.items.length === 0 ? <p>No billable spaces recorded.</p> : <ul className="invites">
        {inputs.spaces.items.map(space => <li key={space.id}>
          <div><strong>{space.code}</strong>
            <small>{[space.kind, space.areaSqm == null ? null : `${space.areaSqm} m²`, space.rateClass,
              space.active ? 'Active' : 'Inactive'].filter(Boolean).join(' · ')}</small>
          </div>
          <button type="button" className="secondary" disabled={busy} onClick={() => setEditing(space)}>Edit {space.code}</button>
        </li>)}
      </ul>}
      {inputs.spaces.nextCursor != null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
        const next = await get<BillingInputs>(path + '?after=' + inputs.spaces.nextCursor)
        setInputs({ ...next, spaces: { ...next.spaces, items: [...inputs.spaces.items, ...next.spaces.items] } })
      })}>Load more spaces</button>}
      <form key={editing?.id ?? 'new-space'} onSubmit={event => {
        event.preventDefault()
        const form = event.currentTarget
        const data = new FormData(form)
        const space = { kind: data.get('kind'), areaSqm: numberField(data, 'areaSqm'), rateClass: data.get('rateClass') || null }
        void run(async () => {
          const spacePath = unitPath + '/spaces'
          if (editing) await post(spacePath + '/' + editing.id, { ...space, active: data.has('active') }, 'PUT')
          else await post(spacePath, { code: data.get('code'), ...space })
          setEditing(undefined)
          form.reset()
          setInputs(await get<BillingInputs>(path))
        }, editing ? 'Space details saved.' : 'Billable space added.')
      }}>
        {editing ? <strong>Edit {editing.code}</strong>
          : <label className="field">Space code<input name="code" maxLength={64} required /></label>}
        <div className="field"><label htmlFor="billing-space-kind">Space type</label>
          <select id="billing-space-kind" name="kind" defaultValue={editing?.kind ?? 'Parking'}>
            {kinds.map(kind => <option key={kind}>{kind}</option>)}
          </select>
        </div>
        <label className="field">Space area (m²)<input name="areaSqm" type="number" min="0.01" max="9999999999.99"
          step="0.01" defaultValue={editing?.areaSqm ?? ''} /></label>
        <label className="field">Space rate class<input name="rateClass" maxLength={64} defaultValue={editing?.rateClass ?? ''} /></label>
        {editing && <label className="check"><input name="active" type="checkbox" defaultChecked={editing.active} />Active for billing</label>}
        <div className="actions">
          <button disabled={busy}>{editing ? 'Save space' : 'Add space'}</button>
          {editing && <button type="button" className="secondary" disabled={busy} onClick={() => setEditing(undefined)}>Cancel</button>}
        </div>
      </form>
    </>}
    {error && <p className="message error" role="alert">{error}</p>}
    {status && <p className="message" role="status">{status}</p>}
  </>
}
