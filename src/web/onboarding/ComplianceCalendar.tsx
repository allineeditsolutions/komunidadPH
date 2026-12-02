import { useEffect, useState } from 'react'
import { describe, get, post } from './api'
import { BillingEmail } from './BillingEmail'

export type ComplianceItem = { id: string; title: string; source: string; responsible: string; dueOn: string;
  reminderDays: number; completedAt: string | null; revision: number; status: keyof typeof complianceStatus; reminderRole: string | null }
export type CompliancePage = { asOf: string; items: ComplianceItem[] }
type Draft = Omit<ComplianceItem, 'completedAt' | 'status'> & { completed: boolean }

export const complianceStatus = {
  overdue: 'Overdue', due_today: 'Due today', due_soon: 'Due soon', upcoming: 'Upcoming', completed: 'Completed',
}
const sources = { Regulatory: 'Regulatory', Bylaws: 'By-laws', Contract: 'Contract', Vendor: 'Vendor document', Internal: 'Internal' }
const reminderRoles = { AssociationAdmin: 'Association administrators', BoardMember: 'Board members',
  PropertyManager: 'Property managers', Treasurer: 'Treasurers' }
const phDate = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeZone: 'UTC' })
export const complianceDate = (value: string) => phDate.format(new Date(value + 'T00:00:00Z'))

export function ComplianceCalendar({ tenant, canManage }: { tenant: string; canManage: boolean }) {
  const path = '/associations/' + tenant + '/compliance'
  const [page, setPage] = useState<CompliancePage>()
  const [reload, setReload] = useState(0)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)
  const [draft, setDraft] = useState<Draft>()
  const [showCompleted, setShowCompleted] = useState(false)

  useEffect(() => {
    let active = true
    setLoading(true)
    void get<CompliancePage>(path).then(result => { if (active) setPage(result) })
      .catch(cause => { if (active) setError(describe(cause)) }).finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [path, reload])

  function edit(item: ComplianceItem): Draft {
    const { completedAt, status, ...fields } = item
    return { ...fields, completed: completedAt !== null }
  }

  async function save(value: Draft, feedback: string) {
    setBusy(true)
    setError('')
    setMessage('')
    try {
      await post<ComplianceItem>(path, value, 'PUT')
      setDraft(undefined)
      setMessage(feedback)
      setReload(value => value + 1)
    } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  const entries = page?.items.filter(item => showCompleted || item.status !== 'completed') ?? []
  return <>
    <div className="office-heading"><h1>Compliance calendar</h1>
      <p>Track association deadlines, responsible officers or teams, and reminders.</p>
    </div>
    <div className="actions compliance-actions">
      {canManage && <button type="button" disabled={busy || loading || !page} onClick={() => setDraft({
        id: crypto.randomUUID(), title: '', source: 'Regulatory', responsible: '', dueOn: page?.asOf ?? '',
        reminderDays: 30, revision: 0, completed: false, reminderRole: null,
      })}>Add deadline</button>}
      <button type="button" className="secondary" disabled={busy || loading} onClick={() => {
        setError('')
        setDraft(undefined)
        setReload(value => value + 1)
      }}>Refresh calendar</button>
      <label className="check"><input type="checkbox" checked={showCompleted}
        onChange={event => setShowCompleted(event.target.checked)} /> Show completed</label>
    </div>
    {error && <p className="message error" role="alert">{error}</p>}
    {message && <p className="message" role="status">{message}</p>}
    {draft && <section className="office-card compliance-editor">
      <h2>{draft.revision === 0 ? 'New deadline' : 'Edit deadline'}</h2>
      <form key={draft.id} onSubmit={event => {
        event.preventDefault()
        const values = new FormData(event.currentTarget)
        void save({ ...draft, title: String(values.get('title')), source: String(values.get('source')),
          responsible: String(values.get('responsible')), dueOn: String(values.get('dueOn')),
          reminderDays: Number(values.get('reminderDays')), reminderRole: String(values.get('reminderRole') || '') || null }, 'Deadline saved.')
      }}>
        <label className="field">Deadline name<input name="title" maxLength={160} required defaultValue={draft.title} /></label>
        <label className="field">Responsible officer or team<input name="responsible" maxLength={100} required defaultValue={draft.responsible} /></label>
        <label className="field">Source<select name="source" defaultValue={draft.source}>
          {Object.entries(sources).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
        </select></label>
        <label className="field">Due date<input name="dueOn" type="date" required defaultValue={draft.dueOn}
          min="1900-01-01" max="2100-12-31" /></label>
        <label className="field">Remind days before due date<input name="reminderDays" type="number" min={0} max={90} step={1}
          defaultValue={draft.reminderDays} required /></label>
        <div className="field">
          <label htmlFor="compliance-reminder-role">Email recipients</label>
          <select id="compliance-reminder-role" name="reminderRole" defaultValue={draft.reminderRole ?? ''}>
            <option value="">In-app reminders only</option>
            {Object.entries(reminderRoles).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
          </select>
        </div>
        <div className="actions">
          <button type="submit" disabled={busy}>Save deadline</button>
          <button type="button" className="secondary" disabled={busy} onClick={() => setDraft(undefined)}>Cancel</button>
        </div>
      </form>
    </section>}
    {loading && <p role="status">Loading deadlines…</p>}
    {page && !loading && <section className="office-card" aria-label="Association deadlines">
      <p className="compliance-asof">Status as of {complianceDate(page.asOf)} (Philippine date).</p>
      {entries.length === 0 ? <p className="dashboard-empty">{showCompleted ? 'No deadlines have been added.' : 'No open deadlines.'}</p> :
        <ul className="compliance-list" role="list">
          {entries.map(item => <li key={item.id}>
            <div><strong>{item.title}</strong><small>{item.responsible} · {sources[item.source as keyof typeof sources]}</small>
              {item.reminderRole && <small>Email recipients · {reminderRoles[item.reminderRole as keyof typeof reminderRoles]}</small>}</div>
            <div><time dateTime={item.dueOn}>{complianceDate(item.dueOn)}</time>
              <small className="compliance-status" data-status={item.status}>{complianceStatus[item.status]}</small></div>
            {canManage && <div className="actions">
              <button className="secondary" type="button" disabled={busy} onClick={() => setDraft(edit(item))}
                aria-label={'Edit ' + item.title}>Edit</button>
              <button className="secondary" type="button" disabled={busy} onClick={() => {
                const value = edit(item)
                void save({ ...value, completed: !value.completed }, value.completed ? 'Deadline reopened.' : 'Deadline completed.')
              }} aria-label={(item.completedAt ? 'Reopen ' : 'Complete ') + item.title}>{item.completedAt ? 'Reopen' : 'Mark complete'}</button>
            </div>}
          </li>)}
        </ul>}
    </section>}
    <BillingEmail path={path + '/email-contact'} purpose="Compliance" />
  </>
}
