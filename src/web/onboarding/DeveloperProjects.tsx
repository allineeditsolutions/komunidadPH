import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { DeveloperReadiness } from './DeveloperReadiness'
import { DeveloperInventory } from './DeveloperInventory'
import { DeveloperBuyerInvitations } from './DeveloperBuyerInvitations'
import { DeveloperHandover } from './DeveloperHandover'
import { ApiError, describe, developerProjectsPath, get, post, projectPath } from './api'
import { complianceDate } from './ComplianceCalendar'
import { formatCentavos } from './money'
import { developerRoleLabel } from './developerRoles'
import type { WorkspacePanel } from './OfficerWorkspace'

const stages = {
  Selling: 'Selling', FirstMoveIns: 'First move-ins', AssociationOrganized: 'Association organized',
  TurnoverPreparation: 'Turnover preparation', TurnedOver: 'Turned over',
} as const
type Stage = keyof typeof stages
type Details = { town: string; plannedUnits: number; phases: number; targetTurnover: string; stage: Stage; revision: number;
  registeredUnits: number; recordedOccupancy: number; collectionRate: number | null; teamCount: number;
  canReadCollections?: boolean; canEdit?: boolean; readiness?: number; soldUnits?: number | null; developerDuesCentavos?: number | null }
type Project = { tenantId: string; name: string; associationType: string; details: Details | null; canReadHandover?: boolean;
  assignedTeam?: { username: string; roles: string[] }[] | null }
type Source = { tenantId: string; name: string; requiresNotice: boolean }
export type DeveloperProjectPortfolio = { asOf: string; projects: Project[]; sources: Source[]; canManageTeam?: boolean }
const number = new Intl.NumberFormat('en-PH')
const template = (project: Project) => project.associationType === 'Hoa' ? 'Subdivision' : 'Condominium'
const collection = (row: Details) => row.canReadCollections === false ? 'Restricted' :
  row.collectionRate === null ? 'No assessed units' : row.collectionRate + '%'

export default function DeveloperProjects({ initial, manage = false, onOpen, onRefresh }: {
  initial?: DeveloperProjectPortfolio; manage?: boolean; onOpen: (id: string, panel: WorkspacePanel) => Promise<void>
  onRefresh?: (data: DeveloperProjectPortfolio) => void
}) {
  const [data, setData] = useState(initial)
  const [loading, setLoading] = useState(!initial)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const [draft, setDraft] = useState<{ id: string; project?: Project }>()
  const [formError, setFormError] = useState('')
  const [buyerInvitations, setBuyerInvitations] = useState(false)
  const sources = data?.sources.filter(source => !source.requiresNotice) ?? []

  useEffect(() => {
    if (initial) return
    let mounted = true
    void get<DeveloperProjectPortfolio>(developerProjectsPath).then(next => { if (mounted) setData(next) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
      .finally(() => { if (mounted) setLoading(false) })
    return () => { mounted = false }
  }, [initial])

  async function refresh() {
    try {
      const next = await get<DeveloperProjectPortfolio>(developerProjectsPath)
      setData(next)
      onRefresh?.(next)
    }
    catch (cause) { setData(undefined); throw cause }
  }

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setMessage('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  function open(id: string, panel: WorkspacePanel) {
    void run(async () => {
      try { await onOpen(id, panel) }
      catch (cause) {
        if (cause instanceof ApiError && cause.status === 403) await refresh().catch(() => undefined)
        throw cause
      }
    })
  }

  function save(values: FormData) {
    if (!draft) return
    const edit = draft.project?.details
    const name = String(values.get('name'))
    const request = {
      id: draft.id, name, town: values.get('town'), plannedUnits: Number(values.get('units')),
      phases: Number(values.get('phases')), targetTurnover: values.get('turnover'),
      ...(edit ? { stage: values.get('stage'), revision: edit.revision } : { template: values.get('template') }),
    }
    setFormError('')
    void run(async () => {
      try {
        const source = edit ? draft.id : String(values.get('source'))
        await post(projectPath(source), request, edit ? 'PUT' : 'POST')
      } catch (cause) { setFormError(describe(cause)); return }
      setDraft(undefined)
      setMessage(edit ? 'Project updated.' : 'Project created.')
      await refresh()
    })
  }

  const projects = data?.projects ?? []
  const buyerProjects = projects.filter(project => project.details && project.details.canEdit !== false && project.details.stage !== 'TurnedOver')
  const visible = projects.flatMap(project => project.details ? [{ name: project.name, ...project.details }] : [])
  const next = visible.filter(row => row.stage !== 'TurnedOver').sort((a, b) => a.targetTurnover.localeCompare(b.targetTurnover))[0]
  const columns = manage ? ['Project', 'Template', 'Phases', 'Planned units', 'Target turnover', 'Team', 'Stage', 'Actions']
    : ['Project', 'Stage', 'Planned units', 'Sold', 'Recorded occupancy', 'Collection rate', 'Developer dues', 'Target turnover', 'Readiness', 'Workspace']

  return <>
    <div className="office-heading portfolio-heading">
      <h1>{manage ? 'Manage projects' : 'All projects'}</h1>
      <p>{manage ? 'Set project phases, planned units, and target turnover dates.' : 'Track the projects assigned to you.'}</p>
      <div className="actions">
        {!manage && buyerProjects.length > 0 && <button type="button" className="secondary" disabled={busy}
          onClick={() => setBuyerInvitations(true)}>Invite new buyers</button>}
        {sources.length > 0 && <button type="button" disabled={busy} onClick={() => {
          setFormError(''); setDraft({ id: crypto.randomUUID() })
        }}>Add project</button>}
        <button type="button" className="secondary" disabled={busy || loading} onClick={() => void run(refresh)}>Refresh projects</button>
      </div>
    </div>
    {loading && <p role="status">Loading projects…</p>}
    {error && <p className="message error" role="alert">{error}</p>}
    {message && <p className="message" role="status">{message}</p>}
    {data?.sources.filter(source => source.requiresNotice).map(source => <div className="office-card dashboard-row" key={source.tenantId}>
      <span>Review the privacy notice for {source.name} to use it for project setup.</span>
      <button type="button" className="secondary" disabled={busy} onClick={() => open(source.tenantId, 'developer-projects')}>
        Review notice</button>
    </div>)}
    {!manage && data && <div className="dashboard-metrics">
      <section className="office-card dashboard-metric"><h2>Projects</h2><p>{number.format(projects.length)}</p></section>
      <section className="office-card dashboard-metric"><h2>Planned units</h2><p>{visible.length || !projects.length
        ? number.format(visible.reduce((sum, row) => sum + row.plannedUnits, 0)) : '—'}</p></section>
      <section className="office-card dashboard-metric"><h2>Recorded sales</h2>
        <p>{visible.some(row => row.soldUnits != null) ? number.format(visible.reduce((sum, row) => sum + (row.soldUnits ?? 0), 0)) : '—'}</p>
      </section>
      <section className="office-card dashboard-metric"><h2>Next turnover target</h2><p>{next ? complianceDate(next.targetTurnover) : '—'}</p>
        {next && <small>{next.name}</small>}</section>
    </div>}
    {data && visible.length < projects.length && <p className="message">Review each project’s privacy notice to include its details in the portfolio totals.</p>}
    {data && <section className="office-card portfolio-table-card" aria-label="Projects">
      {projects.length === 0 ? <p className="dashboard-empty">No projects have been added.</p> :
        <div className="audit-table-wrap" role="region" aria-label="Project summaries" tabIndex={0}>
          <table className="audit-table portfolio-table" role="table">
            <thead><tr>{columns.map(label => <th key={label} scope="col">{label}</th>)}</tr></thead>
            <tbody role="rowgroup">{projects.map(project => {
              const row = project.details
              return <tr key={project.tenantId} role="row">
                <th scope="row" role="rowheader">{project.name}
                  {row && <small>{row.town} · {row.phases} {row.phases === 1 ? 'phase' : 'phases'}</small>}</th>
                {row ? manage ? <>
                  <td data-label="Template" role="cell">{template(project)}</td>
                  <td data-label="Phases" role="cell">{number.format(row.phases)}</td>
                  <td data-label="Planned units" role="cell">{number.format(row.plannedUnits)}</td>
                  <td data-label="Target turnover" role="cell">{complianceDate(row.targetTurnover)}</td>
                  <td data-label="Team" role="cell">{number.format(row.teamCount)}</td>
                  <td data-label="Stage" role="cell"><span className="maintenance-status">{stages[row.stage]}</span></td>
                </> : <>
                  <td data-label="Stage" role="cell"><span className="maintenance-status">{stages[row.stage]}</span></td>
                  <td data-label="Planned units" role="cell"><span>{number.format(row.plannedUnits)}</span>
                    <small className="project-registered">{number.format(row.registeredUnits)} registered</small></td>
                  <td data-label="Sold" role="cell">{row.soldUnits == null ? '—' : number.format(row.soldUnits)}</td>
                  <td data-label="Recorded occupancy" role="cell">{number.format(row.recordedOccupancy)}</td>
                  <td data-label="Collection rate" role="cell">{collection(row)}</td>
                  <td data-label="Developer dues" role="cell">{row.developerDuesCentavos == null ? '—' : formatCentavos(row.developerDuesCentavos)}</td>
                  <td data-label="Target turnover" role="cell">{complianceDate(row.targetTurnover)}</td>
                  <td data-label="Readiness" role="cell">{row.readiness == null ? '—' : row.readiness + '%'}</td>
                </> : <td colSpan={columns.length - 2} role="cell">Privacy acknowledgment required</td>}
                <td role="cell"><div className="actions">
                  <button type="button" className="secondary portfolio-link" disabled={busy}
                    aria-label={(row ? 'Open ' : 'Review privacy notice for ') + project.name}
                    onClick={() => open(project.tenantId, 'project-overview')}>{row ? 'Open' : 'Review notice'}</button>
                  {manage && row && row.canEdit !== false && row.stage !== 'TurnedOver' && <button type="button" className="secondary portfolio-link" disabled={busy}
                    aria-label={'Edit ' + project.name} onClick={() => {
                      setFormError(''); setDraft({ id: project.tenantId, project })
                    }}>Edit</button>}
                </div></td>
              </tr>
            })}</tbody>
          </table>
        </div>}
    </section>}
    {buyerInvitations && <DeveloperBuyerInvitations projects={buyerProjects} onClose={() => setBuyerInvitations(false)} />}
    {draft && <ProjectDialog key={draft.id} project={draft.project} sources={sources} busy={busy}
      error={formError} onSave={save} onClose={() => setDraft(undefined)} />}
  </>
}

function ProjectDialog({ project, sources, busy, error, onSave, onClose }: {
  project?: Project; sources: Source[]; busy: boolean; error: string
  onSave: (form: FormData) => void; onClose: () => void
}) {
  const dialog = useRef<HTMLDialogElement>(null)
  useEffect(() => { dialog.current?.showModal() }, [])
  const details = project?.details
  return <dialog ref={dialog} aria-labelledby="developer-project-form" className="office-card project-dialog"
    onCancel={event => { event.preventDefault(); if (!busy) onClose() }}>
    <h2 id="developer-project-form">{project ? 'Edit project' : 'Add project'}</h2>
    <form onSubmit={event => { event.preventDefault(); onSave(new FormData(event.currentTarget)) }}>
      <label className="field">Project name<input name="name" maxLength={200} defaultValue={project?.name} required /></label>
      <label className="field">Town<input name="town" maxLength={120} defaultValue={details?.town} required /></label>
      {project ? <p>Association template · {template(project)}</p> : <>
        <label className="field"><span>Association template</span><select name="template">
          <option>Subdivision</option><option>Condominium</option>
        </select></label>
        <label className="field"><span>Source association</span><select name="source" required>
          {sources.map(source => <option key={source.tenantId} value={source.tenantId}>{source.name}</option>)}
        </select></label>
      </>}
      <div className="grid">
        <label className="field">Planned units<input name="units" type="number" min={1} max={1_000_000} defaultValue={details?.plannedUnits} required /></label>
        <label className="field">Phases<input name="phases" type="number" min={1} max={1000} defaultValue={details?.phases} required /></label>
      </div>
      <label className="field">Target turnover<input name="turnover" type="date" min="1900-01-01" max="9998-12-31"
        defaultValue={details?.targetTurnover} required /></label>
      {details && <label className="field"><span>Stage</span><select name="stage" defaultValue={details.stage}>
        {Object.entries(stages).filter(([key]) => key !== 'TurnedOver').map(([key, label]) => <option value={key} key={key}>{label}</option>)}
      </select></label>}
      {error && <p className="message error" role="alert">{error}</p>}
      <div className="actions">
        <button type="submit" disabled={busy}>{project ? 'Save project' : 'Create project'}</button>
        <button className="secondary" type="button" disabled={busy} onClick={onClose}>Cancel</button>
      </div>
    </form>
  </dialog>
}

export function ProjectView({ tenant, name, panel, onOpen, onReadiness, onHandover, onManageTeam }: {
  tenant: string; name: string; panel: 'project-overview' | 'project-readiness' | 'project-inventory' | 'project-handover'
  onOpen?: (tenant: string, panel: WorkspacePanel) => Promise<void>
  onReadiness?: () => void; onHandover?: () => void; onManageTeam?: () => void
}) {
  const [choices, setChoices] = useState<Project[]>()
  const [switching, setSwitching] = useState(false)
  const [switchError, setSwitchError] = useState('')
  const showSwitcher = Boolean(onOpen)

  useEffect(() => {
    if (!showSwitcher) return
    let mounted = true
    void get<DeveloperProjectPortfolio>(developerProjectsPath).then(row => { if (mounted) setChoices(row.projects) })
      .catch(cause => { if (mounted) setSwitchError(describe(cause)) })
    return () => { mounted = false }
  }, [showSwitcher])

  async function switchProject(id: string) {
    if (!onOpen || id === tenant) return
    setSwitching(true)
    setSwitchError('')
    try { await onOpen(id, panel) }
    catch (cause) {
      setSwitchError(describe(cause))
      if (cause instanceof ApiError && (cause.status === 403 || cause.status === 404)) {
        try { setChoices((await get<DeveloperProjectPortfolio>(developerProjectsPath)).projects) }
        catch { setChoices([]) }
      }
    } finally { setSwitching(false) }
  }

  const allowedChoices = choices?.filter(project =>
    (panel !== 'project-inventory' || project.details?.canReadCollections !== false) &&
    (panel !== 'project-handover' || project.canReadHandover === true))
  const switcher = showSwitcher && <div className="project-switcher">
    <label className="field"><span>Project</span>
      <select aria-label="Switch project" value={tenant} disabled={switching || !allowedChoices?.some(choice => choice.tenantId !== tenant)}
        onChange={event => void switchProject(event.target.value)}>
        {!allowedChoices?.some(choice => choice.tenantId === tenant) && <option value={tenant}>{name}</option>}
        {allowedChoices?.map(project => <option value={project.tenantId} key={project.tenantId}>
          {project.name}{!project.details ? ' (privacy notice required)' : ''}
        </option>)}
      </select>
    </label>
    {switching && <small role="status">Switching project…</small>}
    {switchError && <p className="message error" role="alert">{switchError}</p>}
  </div>
  if (panel === 'project-inventory') return <DeveloperInventory tenant={tenant} switcher={switcher} />
  if (panel === 'project-handover') return <DeveloperHandover tenant={tenant} switcher={switcher} onReadiness={onReadiness} />
  return panel === 'project-readiness' ? <DeveloperReadiness tenant={tenant} switcher={switcher} onHandover={onHandover} />
    : <ProjectOverview tenant={tenant} switcher={switcher} onReadiness={onReadiness} onManageTeam={onManageTeam} />
}

function ProjectOverview({ tenant, switcher, onReadiness, onManageTeam }: {
  tenant: string; switcher: ReactNode; onReadiness?: () => void; onManageTeam?: () => void
}) {
  const [project, setProject] = useState<Project>()
  const [error, setError] = useState('')
  useEffect(() => {
    let mounted = true
    void get<Project>(projectPath(tenant)).then(row => { if (mounted) setProject(row) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [tenant])
  if (error) return <>{switcher}<p className="message error" role="alert">{error}</p></>
  if (!project?.details) return <>{switcher}<p role="status">Loading project overview…</p></>
  const details = project.details
  const metrics = [['Planned units', number.format(details.plannedUnits)], ['Registered units', number.format(details.registeredUnits)],
    ['Recorded occupancy', number.format(details.recordedOccupancy)],
    ['Collection rate', collection(details)]]
  return <>
    <div className="office-heading selected-project-heading">
      <div><h1>{project.name}</h1>
        <p>{details.town} · {template(project)} · {details.phases} {details.phases === 1 ? 'phase' : 'phases'}</p>
        <p>Target turnover <time dateTime={details.targetTurnover}>{complianceDate(details.targetTurnover)}</time></p>
        {details.soldUnits != null && <p>{number.format(details.soldUnits)} recorded sold
          {details.developerDuesCentavos != null && <> · {formatCentavos(details.developerDuesCentavos)} developer dues outstanding</>}</p>}
      </div>
      {switcher}
    </div>
    <div className="dashboard-metrics">{metrics.map(([label, value]) => <section className="office-card dashboard-metric" key={label}>
      <h2>{label}</h2><p>{value}</p>
    </section>)}</div>
    <section className="office-card portfolio-table-card"><div className="portfolio-table-heading"><h2>Project stage</h2></div>
      <ol className="project-stages">{Object.entries(stages).map(([key, label]) =>
        <li key={key} aria-current={key === details.stage ? 'step' : undefined}>{label}</li>)}</ol>
    </section>
    <div className="dashboard-panels project-overview-details">
      <section className="office-card portfolio-table-card" aria-labelledby="project-overview-readiness">
        <h2 id="project-overview-readiness">Turnover readiness</h2>
        {details.readiness != null && <>
          <p><strong>{details.readiness}% complete</strong></p>
          <progress className="readiness-progress" aria-label="Turnover readiness" max={100} value={details.readiness} />
        </>}
        {onReadiness && <div className="actions"><button type="button" className="secondary" onClick={onReadiness}>Open checklist</button></div>}
      </section>
      <section className="office-card portfolio-table-card" aria-labelledby="project-overview-team">
        <h2 id="project-overview-team">Team on this project</h2>
        <p>{number.format(details.teamCount)} active {details.teamCount === 1 ? 'account' : 'accounts'}</p>
        {!!project.assignedTeam?.length && <ul className="readiness-list">
          {project.assignedTeam.map(member => <li className="dashboard-row" key={member.username}>
            <strong>{member.username}</strong>
            <span>{member.roles.map(developerRoleLabel).join(' · ')}</span>
          </li>)}
        </ul>}
        {project.assignedTeam && details.teamCount > project.assignedTeam.length &&
          <p>Showing {number.format(project.assignedTeam.length)} of {number.format(details.teamCount)} active accounts.</p>}
        {project.assignedTeam && onManageTeam && <div className="actions">
          <button type="button" className="secondary" onClick={onManageTeam}>Manage access</button></div>}
      </section>
    </div>
  </>
}
