import { useEffect, useState } from 'react'
import { describe, get, post } from './api'

type Member = { userId: string; role: string; startsAt: string; endsAt: string | null; isRevoked: boolean }
type Page<T> = { items: T[]; nextCursor: number | null }
type Plan = { outgoingUserId: string; successorUserId: string; role: string; effectiveAt: string; successorEndsAt: string }
type Handover = { id: string; plan: Plan; status: string }
const officerRoles = ['AssociationAdmin', 'Treasurer', 'BuildingAdministrator', 'AdminStaff', 'BoardMember',
  'AuditCommittee', 'PropertyManager', 'DeveloperRepresentative']
const title = (value: string) => value.replace(/([a-z])([A-Z])/g, '$1 $2')
const date = (value: string) => new Date(value).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' })

export function Turnover({ tenant }: { tenant: string }) {
  const base = '/associations/' + tenant
  const endpoint = base + '/officer-turnovers'
  const [members, setMembers] = useState<Page<Member>>()
  const [handovers, setHandovers] = useState<Page<Handover>>()
  const [plan, setPlan] = useState<Plan>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')
  const [cancelId, setCancelId] = useState<string>()

  useEffect(() => {
    let active = true
    void get<Page<Handover>>(endpoint).then(async history => {
      const roster = await get<Page<Member>>(base + '/memberships')
      if (active) { setHandovers(history); setMembers(roster) }
    }).catch(error => { if (active) setError(describe(error)) })
    return () => { active = false }
  }, [base, endpoint])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setStatus('')
    try { await action() } catch (error) { setError(describe(error)) } finally { setBusy(false) }
  }

  async function refresh() { setHandovers(await get<Page<Handover>>(endpoint)) }

  return <>
    <h1>Officer turnover</h1>
    {members && <form onChange={() => setPlan(undefined)} onSubmit={event => {
      event.preventDefault()
      const fields = new FormData(event.currentTarget)
      const [outgoingUserId, role] = String(fields.get('outgoing')).split(':')
      void run(async () => {
        setPlan(await post<Plan>(endpoint + '/preview', {
          outgoingUserId, successorUserId: fields.get('successor'), role,
          successorEndsAt: new Date(String(fields.get('endsAt'))).toISOString(),
        }))
      })
    }}>
      <div className="field">
        <label htmlFor="turnover-outgoing">Outgoing officer</label>
        <select id="turnover-outgoing" name="outgoing" required defaultValue="">
          <option value="" disabled>Select an officer</option>
          {members.items.filter(x => officerRoles.includes(x.role) && !x.isRevoked &&
            new Date(x.startsAt).getTime() <= Date.now() && x.endsAt && new Date(x.endsAt).getTime() > Date.now())
            .map(x => <option key={x.userId + x.role} value={x.userId + ':' + x.role}>{title(x.role)} · {x.userId}</option>)}
        </select>
      </div>
      <div className="field">
        <label htmlFor="turnover-successor">Successor</label>
        <select id="turnover-successor" name="successor" required defaultValue="">
          <option value="" disabled>Select a member</option>
          {[...new Set(members.items.filter(x => !x.isRevoked && new Date(x.startsAt).getTime() <= Date.now() &&
            (!x.endsAt || new Date(x.endsAt).getTime() > Date.now())).map(x => x.userId))]
            .map(id => <option key={id} value={id}>{id}</option>)}
        </select>
      </div>
      {members.nextCursor !== null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
        const next = await get<Page<Member>>(base + '/memberships?after=' + members.nextCursor)
        setMembers({ ...next, items: [...members.items, ...next.items] })
      })}>Load more members</button>}
      <label className="field">Successor’s term ends (local time)<input name="endsAt" type="datetime-local" required /></label>
      <button disabled={busy}>Review handover</button>
    </form>}
    {plan && <div className="message">
      <h2>Review handover</h2>
      <p>The outgoing {title(plan.role)} term ends and the successor’s term starts on <strong>{date(plan.effectiveAt)}</strong>.
        The successor’s term ends on <strong>{date(plan.successorEndsAt)}</strong>.</p>
      <p>Outgoing officer <code>{plan.outgoingUserId}</code><br />Successor <code>{plan.successorUserId}</code></p>
      <button type="button" disabled={busy} onClick={() => void run(async () => {
        await post(endpoint, { ...plan, expectedEffectiveAt: plan.effectiveAt })
        setPlan(undefined)
        setStatus('Handover scheduled.')
        await refresh()
      })}>Schedule handover</button>
    </div>}
    {error && <p className="message error" role="alert">{error}</p>}
    {status && <p className="message" role="status">{status}</p>}
    {handovers && <>
      <h2>Handover history</h2>
      {handovers.items.length === 0 ? <p>No handovers yet.</p> : <ul className="invites">
        {handovers.items.map(x => <li key={x.id}><div>
          <strong>{title(x.plan.role)}</strong>
          <small>{title(x.status)} · {date(x.plan.effectiveAt)}</small>
          <small>From {x.plan.outgoingUserId} to {x.plan.successorUserId}</small>
        </div>{x.status === 'scheduled' && (cancelId === x.id
          ? <div className="actions"><button type="button" disabled={busy} onClick={() => void run(async () => {
            await post(endpoint + '/' + x.id + '/cancel', {})
            setCancelId(undefined)
            setStatus('Handover cancelled.')
            await refresh()
          })}>Confirm cancellation</button>
            <button type="button" className="secondary" onClick={() => setCancelId(undefined)}>Keep handover</button></div>
          : <button type="button" className="secondary" disabled={busy} onClick={() => setCancelId(x.id)}>Cancel handover</button>
        )}</li>)}
      </ul>}
      {handovers.nextCursor !== null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
        const next = await get<Page<Handover>>(endpoint + '?after=' + handovers.nextCursor)
        setHandovers({ ...next, items: [...handovers.items, ...next.items] })
      })}>Load more handovers</button>}
    </>}
  </>
}
