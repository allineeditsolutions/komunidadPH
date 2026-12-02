import { useEffect, useState } from 'react'
import { describe, get, post } from './api'

type Page<T> = { items: T[]; nextCursor: number | null }
type Node = { id: string; parentId: string | null; kind: string; code: string }
type Occupancy = { id: string; name: string; kind: string; relation: string; startsOn: string; endsOn: string | null;
  isActive: boolean; residentGrantId: string | null }
type Grant = { id: string; userId: string; role: string; endsAt: string | null; revokedAt: string | null }
type Profile = { propertyNodeId: string | null; areaSqm: number | null; asOf: string;
  designatedTenantId: string | null; billTo: Occupancy | null; occupancies: Page<Occupancy> }

const parentKinds: Record<string, string[]> = { Block: ['Phase'], Tower: ['Building'], Floor: ['Building', 'Tower'] }
const relationshipLabel = (value: string) => value === 'CoOwner' ? 'Co-owner' : value

export function UnitProperty({ unitsPath, unitId, associationType, grants }: {
  unitsPath: string; unitId: string; associationType: string; grants: Grant[]
}) {
  const unitPath = unitsPath + '/' + unitId
  const propertyPath = unitPath + '/property'
  const nodesPath = unitsPath + '/property-nodes'
  const hoa = associationType === 'Hoa'
  const kinds = hoa ? ['Phase', 'Block'] : ['Building', 'Tower', 'Floor']
  const leaf = hoa ? 'Block' : 'Floor'
  const [profile, setProfile] = useState<Profile>()
  const [nodes, setNodes] = useState<Page<Node>>()
  const [nodeKind, setNodeKind] = useState(leaf)
  const [relation, setRelation] = useState('Owner')
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState('')
  const [error, setError] = useState('')
  const residentGrants = grants.filter(grant => grant.role === 'Resident' && !grant.revokedAt &&
    grant.endsAt && Date.parse(grant.endsAt) > Date.now())

  useEffect(() => {
    let mounted = true
    void Promise.all([get<Profile>(propertyPath), get<Page<Node>>(nodesPath)]).then(([details, locations]) => {
      if (mounted) { setProfile(details); setNodes(locations) }
    }).catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [propertyPath, nodesPath])

  async function run(action: () => Promise<void>, success = '') {
    setBusy(true)
    setNotice('')
    setError('')
    try {
      await action()
      setNotice(success)
    } catch (cause) {
      setError(describe(cause))
    } finally {
      setBusy(false)
    }
  }

  function loadProfile() {
    return get<Profile>(propertyPath).then(setProfile)
  }

  function locationLabel(node: Node): string {
    const parent = nodes?.items.find(item => item.id === node.parentId)
    return (parent ? locationLabel(parent) + ' / ' : '') + node.kind + ' ' + node.code
  }

  const activeTenants = profile?.occupancies.items.filter(item => item.isActive && item.relation === 'Tenant') ?? []
  const selectedTenant = profile?.billTo?.relation === 'Tenant' ? profile.billTo : undefined
  if (selectedTenant && !activeTenants.some(item => item.id === selectedTenant.id)) activeTenants.unshift(selectedTenant)
  const selectedLocation = nodes?.items.some(node => node.id === profile?.propertyNodeId)

  return <div className="unit-property">
    <h3>Property and billing contacts</h3>
    {!profile && !error && <p role="status">Loading property details…</p>}
    {profile && nodes && <>
      <details open>
        <summary>Property details</summary>
        <form key={`${profile.propertyNodeId}:${profile.areaSqm}`} onSubmit={event => {
          event.preventDefault()
          const data = new FormData(event.currentTarget)
          const area = String(data.get('area'))
          void run(async () => {
            await post(propertyPath, {
              propertyNodeId: data.get('node') || null, areaSqm: area ? Number(area) : null,
            }, 'PUT')
            await loadProfile()
          }, 'Property details saved.')
        }}>
          <div className="field">
            <label htmlFor="unit-location">{leaf}</label>
            <select id="unit-location" name="node" defaultValue={profile.propertyNodeId ?? ''}>
              <option value="">Unassigned</option>
              {profile.propertyNodeId && !selectedLocation && <option value={profile.propertyNodeId}>Current location</option>}
              {nodes.items.filter(node => node.kind === leaf).map(node => <option key={node.id} value={node.id}>{locationLabel(node)}</option>)}
            </select>
          </div>
          <label className="field">Area (m²)<input name="area" type="number" min="0.01" max="9999999999.99" step="0.01"
            defaultValue={profile.areaSqm ?? ''} /></label>
          <button disabled={busy}>Save property details</button>
        </form>
        {nodes.nextCursor != null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
          const next = await get<Page<Node>>(nodesPath + '?after=' + nodes.nextCursor)
          setNodes({ ...next, items: [...nodes.items, ...next.items.filter(node => !nodes.items.some(item => item.id === node.id))] })
        })}>Load more locations</button>}
        <details>
          <summary>Add a property location</summary>
          <form onSubmit={event => {
            event.preventDefault()
            const form = event.currentTarget
            const data = new FormData(form)
            void run(async () => {
              const node = await post<Node>(nodesPath, { code: data.get('code'), kind: nodeKind, parentId: data.get('parent') || null })
              setNodes({ ...nodes, items: [...nodes.items, node] })
              form.reset()
            }, 'Property location added.')
          }}>
            <div className="field">
              <label htmlFor="location-kind">Location type</label>
              <select id="location-kind" value={nodeKind} onChange={event => setNodeKind(event.target.value)}>
                {kinds.map(kind => <option key={kind}>{kind}</option>)}
              </select>
            </div>
            <label className="field">Location code<input name="code" required maxLength={64} /></label>
            {parentKinds[nodeKind] && <div className="field">
              <label htmlFor="location-parent">Parent location</label>
              <select id="location-parent" key={nodeKind} name="parent" required={nodeKind === 'Floor'} defaultValue="">
                <option value="">{nodeKind === 'Floor' ? 'Select a building or tower' : 'None'}</option>
                {nodes.items.filter(node => parentKinds[nodeKind].includes(node.kind))
                  .map(node => <option key={node.id} value={node.id}>{locationLabel(node)}</option>)}
              </select>
            </div>}
            <button disabled={busy}>Add location</button>
          </form>
        </details>
      </details>
      <details>
        <summary>Owners and occupants</summary>
        {profile.occupancies.items.length ? <ul className="invites">
          {profile.occupancies.items.map(person => <li key={person.id}>
            <div><strong>{person.name}</strong><small>{relationshipLabel(person.relation)} · {person.kind}</small>
              <small>{person.startsOn} – {person.endsOn ?? 'Ongoing'}{person.isActive ? ' · Current' : ''}</small>
            </div>
            {(!person.endsOn || person.endsOn > profile.asOf) && <details>
              <summary>End term</summary>
              <form onSubmit={event => {
                event.preventDefault()
                const date = new FormData(event.currentTarget).get('end')
                void run(async () => {
                  await post(unitPath + '/occupancies/' + person.id + '/end', { endsOn: date }, 'PUT')
                  await loadProfile()
                }, 'Occupancy end date saved.')
              }}>
                <label className="field">End date (exclusive)<input name="end" type="date" min={profile.asOf} max={person.endsOn ?? undefined} required /></label>
                <button disabled={busy}>Save end date</button>
              </form>
            </details>}
          </li>)}
        </ul> : <p>No ownership or occupancy recorded.</p>}
        {profile.occupancies.nextCursor != null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
          const next = await get<Profile>(propertyPath + '?after=' + profile.occupancies.nextCursor)
          setProfile({ ...next, occupancies: { ...next.occupancies, items: [...profile.occupancies.items, ...next.occupancies.items] } })
        })}>Load more occupancies</button>}
        <form onSubmit={event => {
          event.preventDefault()
          const form = event.currentTarget
          const data = new FormData(form)
          void run(async () => {
            await post(unitPath + '/occupancies', {
              name: data.get('name'), kind: data.get('kind'), relation, startsOn: data.get('start'), endsOn: data.get('end') || null,
            })
            form.reset()
            await loadProfile()
          }, 'Occupancy added.')
        }}>
          <label className="field">Name<input name="name" required maxLength={160} /></label>
          <div className="field"><label htmlFor="occupant-kind">Person or organization</label>
            <select id="occupant-kind" name="kind"><option>Individual</option><option>Corporate</option></select></div>
          <div className="field"><label htmlFor="occupancy-relation">Relationship</label>
            <select id="occupancy-relation" value={relation} onChange={event => setRelation(event.target.value)}>
            {['Owner', 'CoOwner', 'Tenant', 'Household'].map(item => <option value={item} key={item}>{relationshipLabel(item)}</option>)}
          </select></div>
          <div className="grid">
            <label className="field">Start date<input type="date" name="start" defaultValue={profile.asOf} required /></label>
            <label className="field">End date (exclusive)<input type="date" name="end" required={relation === 'Tenant'} /></label>
          </div>
          <button disabled={busy}>Add occupancy</button>
        </form>
      </details>
      <details>
        <summary>Bill-to recipient</summary>
        <p>{profile.billTo ? `Current recipient: ${profile.billTo.name} (${profile.billTo.relation.toLowerCase()})` : 'No current recipient.'}</p>
        {profile.designatedTenantId && !selectedTenant && <p>The previous tenant designation is inactive. Billing defaults to the current owner.</p>}
        <form key={profile.designatedTenantId ?? 'owner'} onSubmit={event => {
          event.preventDefault()
          const occupancyId = new FormData(event.currentTarget).get('recipient') || null
          void run(async () => {
            await post(unitPath + '/bill-to', { occupancyId }, 'PUT')
            await loadProfile()
          }, 'Bill-to recipient saved.')
        }}>
          <div className="field">
            <label htmlFor="billing-recipient">Send the bill to</label>
            <select id="billing-recipient" name="recipient" defaultValue={selectedTenant?.id ?? ''}>
              <option value="">Current owner (default)</option>
              {activeTenants.map(item => <option key={item.id} value={item.id}>{item.name} (tenant)</option>)}
            </select>
          </div>
          <button disabled={busy}>Save recipient</button>
        </form>
        {selectedTenant && <form key={selectedTenant.id + ':' + selectedTenant.residentGrantId} onSubmit={event => {
          event.preventDefault()
          const grantId = new FormData(event.currentTarget).get('residentGrant') || null
          void run(async () => {
            await post(unitPath + '/occupancies/' + selectedTenant.id + '/resident-access', { grantId }, 'PUT')
            await loadProfile()
          }, grantId ? 'Resident billing access linked.' : 'Resident billing access removed.')
        }}>
          <label className="field">Resident account for {selectedTenant.name}
            <select name="residentGrant" defaultValue={selectedTenant.residentGrantId ?? ''} disabled={busy}>
              <option value="">No linked account</option>
              {selectedTenant.residentGrantId && !residentGrants.some(grant => grant.id === selectedTenant.residentGrantId) &&
                <option value={selectedTenant.residentGrantId} disabled>Current grant unavailable</option>}
              {residentGrants.map(grant => <option key={grant.id} value={grant.id}>{grant.userId}</option>)}
            </select>
          </label>
          {residentGrants.length === 0 && <p>Add or load an active Resident grant under Member access grants.</p>}
          <button disabled={busy}>Save resident billing access</button>
        </form>}
      </details>
    </>}
    {error && <p className="message error" role="alert">{error}</p>}
    {notice && <p className="message" role="status">{notice}</p>}
  </div>
}
