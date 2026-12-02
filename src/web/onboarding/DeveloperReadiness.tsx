import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { ApiError, describe, get, post } from './api'
import { complianceDate } from './ComplianceCalendar'

const requirements: Record<string, [string, string]> = {
  ReconciledRecords: ['Records complete and reconciled', 'Ledger, member records, and opening balances signed off.'],
  Registration: ['Association registration confirmed', 'Record the registration certificate reference.'],
  Bylaws: ['By-laws adopted', 'Record the adopted by-laws and committee appointments.'],
  UnsoldDues: ['Unsold-unit dues settled by the developer', 'Updates from classified units and posted developer dues.'],
  Election: ['First election held and officers seated', 'Record the certified election results.'],
  Banking: ['Bank accounts and signatories transferred', 'Record confirmation of the transfer to elected officers.'],
  OpenWork: ['Open tickets, disputes, and deadlines listed', 'Reference the list shared with the incoming board.'],
  CommonAreas: ['Common areas and as-built plans handed over', 'Reference plans, permits, warranties, and the handover record.'],
  VendorContracts: ['Vendor contracts assigned to the association', 'Reference the assigned service contracts.'],
}

type Item = { requirement: string; completed: boolean; evidence: string | null; updatedAt: string | null; revision: number; tracksDues: boolean }
type Readiness = { projectName: string; targetTurnover: string; daysToTurnover: number; turnedOver: boolean;
  completion: number; canEdit: boolean; items: Item[] }

export const readinessRequirementLabel = (requirement: string) => requirements[requirement]?.[0] ?? requirement

export function DeveloperReadiness({ tenant, switcher, onHandover }: {
  tenant: string; switcher: ReactNode; onHandover?: () => void
}) {
  const path = '/associations/' + tenant + '/developer-project/readiness'
  const [data, setData] = useState<Readiness>()
  const [draft, setDraft] = useState<Item>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')

  useEffect(() => {
    let mounted = true
    void get<Readiness>(path).then(row => { if (mounted) setData(row) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [path])

  async function save(item: Item, form: FormData) {
    setBusy(true)
    setError('')
    setMessage('')
    try {
      await post(path + '/' + item.requirement, {
        completed: form.has('completed'), evidence: form.get('evidence'), revision: item.revision,
      }, 'PUT')
      setData(await get<Readiness>(path))
      setDraft(undefined)
      setMessage('Checklist item saved.')
    } catch (cause) {
      setError(describe(cause))
      if (cause instanceof ApiError && cause.status === 409) {
        try {
          setData(await get<Readiness>(path))
          setDraft(undefined)
        } catch (refreshError) { setError(describe(refreshError)) }
      }
    } finally { setBusy(false) }
  }

  const done = data?.items.filter(item => item.completed).length ?? 0
  return <>
    <div className="office-heading selected-project-heading">
      <div><h1>Turnover readiness</h1>{data && <p>{data.projectName}</p>}</div>{switcher}
    </div>
    {error && !draft && <p className="message error" role="alert">{error}</p>}
    {message && <p className="message" role="status">{message}</p>}
    {!data && !error && <p role="status">Loading turnover readiness…</p>}
    {data && <>
      <div className="dashboard-metrics readiness-metrics">
        <section className="office-card dashboard-metric"><h2>Readiness</h2><p>{data.completion}%</p>
          <small>{done} of {data.items.length} items done</small></section>
        <section className="office-card dashboard-metric"><h2>Days to turnover</h2><p>{data.daysToTurnover}</p>
          <small>{data.turnedOver ? 'Turned over' : <>Target <time dateTime={data.targetTurnover}>{complianceDate(data.targetTurnover)}</time></>}</small></section>
        <section className="office-card dashboard-metric"><h2>Open items for the board</h2><p>{data.items.length - done}</p></section>
      </div>
      <section className="office-card portfolio-table-card" aria-labelledby="readiness-checklist">
        <div className="portfolio-table-heading">
          <h2 id="readiness-checklist">Turnover checklist</h2>
          <progress className="readiness-progress" aria-label="Checklist completion" value={data.completion} max={100} />
        </div>
        <ul className="readiness-list">{data.items.map(item => {
          const [title, description] = requirements[item.requirement] ?? [item.requirement, '']
          const editing = draft?.requirement === item.requirement
          return <li key={item.requirement} className="readiness-item">
            <div className="readiness-item-heading">
              <div><h3>{title}</h3><p>{description}</p>
                {item.evidence && <p className="readiness-evidence"><strong>Evidence</strong> {item.evidence}</p>}
                {item.updatedAt && <small>Updated {new Date(item.updatedAt).toLocaleDateString('en-PH', {
                  dateStyle: 'medium', timeZone: 'Asia/Manila',
                })}</small>}
              </div>
              <div className="actions">
                <span className="maintenance-status">{item.completed ? 'Done' : 'Open'}</span>
                {data.canEdit && !item.tracksDues && !editing && <button className="secondary" type="button"
                  disabled={busy} aria-label={'Update ' + title} onClick={() => { setDraft(item); setError(''); setMessage('') }}>Update</button>}
              </div>
            </div>
            {editing && <form className="readiness-edit" onSubmit={event => {
              event.preventDefault(); void save(item, new FormData(event.currentTarget))
            }}>
              <label className="check"><input type="checkbox" name="completed" defaultChecked={item.completed} /> Mark done</label>
              <label className="field">Evidence reference<input name="evidence" maxLength={500} defaultValue={item.evidence ?? ''}
                aria-describedby={'evidence-' + item.requirement} /></label>
              <small id={'evidence-' + item.requirement}>Use a document or record reference. Required to mark this item done.</small>
              {error && <p className="message error" role="alert">{error}</p>}
              <div className="actions">
                <button disabled={busy}>Save item</button>
                <button className="secondary" type="button" disabled={busy} onClick={() => setDraft(undefined)}>Cancel</button>
              </div>
            </form>}
          </li>
        })}</ul>
      </section>
      {onHandover && <div className="actions handover-actions"><button type="button" className="secondary"
        onClick={onHandover}>Go to handover package</button></div>}
    </>}
  </>
}
