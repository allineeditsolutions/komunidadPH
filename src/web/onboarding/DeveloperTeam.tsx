import { useEffect, useRef, useState } from 'react'
import { describe, get, post } from './api'
import { developerRoleLabel, developerStaffRoles, isDeveloperStaff } from './developerRoles'
import type { WorkspacePanel } from './OfficerWorkspace'

type Assignment = { userId: string; username: string; role: string; status: 'Active' | 'Scheduled' | 'Revoked' | 'Expired'; endsAt: string | null }
type Pending = { id: string; username: string; role: string; expiresAt: string }
type Project = { tenantId: string; name: string; requiresNotice: boolean; assignments: Assignment[]; invitations: Pending[] }
type Team = { projects: Project[] }
type Issued = { id: string; tenantId: string; token: string; expiresAt: string; projectName: string }
type Draft = { username?: string; role?: string }
type Revocation = { project: Project; assignment: Assignment } | { project: Project; invitation: Pending }
const date = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeZone: 'Asia/Manila' })
const path = '/developer/team'
const active = (assignment: Assignment) => assignment.status === 'Active' || assignment.status === 'Scheduled'

export default function DeveloperTeam({ onOpen }: { onOpen: (tenant: string, panel: WorkspacePanel) => Promise<void> }) {
  const [team, setTeam] = useState<Team>()
  const [error, setError] = useState('')
  const [formError, setFormError] = useState('')
  const [status, setStatus] = useState('')
  const [draft, setDraft] = useState<Draft>()
  const [confirmation, setConfirmation] = useState<Revocation>()
  const [issued, setIssued] = useState<Issued[]>([])
  const [busy, setBusy] = useState(false)
  const [loading, setLoading] = useState(true)

  useEffect(() => {
    let mounted = true
    void get<Team>(path).then(value => { if (mounted) setTeam(value) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
      .finally(() => { if (mounted) setLoading(false) })
    return () => { mounted = false }
  }, [])

  async function refresh() {
    try { setTeam(await get<Team>(path)) }
    catch (cause) { setTeam(undefined); throw cause }
  }

  async function run(action: () => Promise<void>, localError = false) {
    setBusy(true)
    setStatus('')
    setError('')
    setFormError('')
    try { await action() }
    catch (cause) { (localError ? setFormError : setError)(describe(cause)) }
    finally { setBusy(false) }
  }

  function showDraft(next: Draft) { setFormError(''); setDraft(next) }
  function showConfirmation(next: Revocation) { setFormError(''); setConfirmation(next) }
  const projects = team?.projects.filter(project => !project.requiresNotice) ?? []
  const members = new Map<string, { username: string; role: string; projects: Map<string, Assignment> }>()
  for (const project of projects) {
    for (const assignment of project.assignments) {
      const key = assignment.userId + ':' + assignment.role
      const member = members.get(key) ?? { username: assignment.username, role: assignment.role, projects: new Map() }
      member.projects.set(project.tenantId, assignment)
      members.set(key, member)
    }
  }
  const pending = projects.flatMap(project => project.invitations.map(invitation => ({ project, invitation })))
  const available = projects.filter(project => !draft?.username || !project.assignments.some(assignment =>
    assignment.username.toUpperCase() === draft.username?.toUpperCase() && assignment.role === draft.role && active(assignment)))

  return <>
    <div className="office-heading portfolio-heading"><h1>Team and access</h1>
      <p>Invite staff to the projects they handle and review each project appointment.</p>
      <div className="actions">
        {projects.length > 0 && <button type="button" disabled={busy} onClick={() => showDraft({})}>Invite team member</button>}
        <button type="button" className="secondary" disabled={busy || loading} onClick={() => void run(refresh)}>Refresh team</button>
      </div>
    </div>
    {loading && <p role="status">Loading team assignments…</p>}
    {status && <p className="message" role="status">{status}</p>}
    {error && <p className="message error" role="alert">{error}</p>}
    {team?.projects.filter(project => project.requiresNotice).map(project => <div className="dashboard-row office-card" key={project.tenantId}>
      <span>Review the privacy notice for {project.name} to see its team.</span>
      <button type="button" className="secondary" disabled={busy}
        onClick={() => void run(() => onOpen(project.tenantId, 'team-and-access'))}>Review notice</button>
    </div>)}
    {team && <section className="office-card portfolio-table-card" aria-label="Project assignments">
      <div className="portfolio-table-heading"><h2>Project assignments</h2></div>
      {projects.length === 0 ? <p className="dashboard-empty">No projects available for team management.</p> :
        <div className="audit-table-wrap" role="region" aria-label="Team assignment matrix" tabIndex={0}>
          <table className="audit-table team-matrix" role="table">
            <thead><tr><th scope="col">Account</th><th scope="col">Role</th>
              {projects.map(project => <th scope="col" key={project.tenantId}>{project.name}</th>)}
            </tr></thead>
            <tbody role="rowgroup">{[...members].sort(([, a], [, b]) => a.username.localeCompare(b.username)).map(([key, member]) =>
              <tr key={key} role="row"><th scope="row" role="rowheader">{member.username}
                {isDeveloperStaff(member.role) && <div>
                  <button type="button" className="secondary portfolio-link" disabled={busy || member.projects.size === projects.length &&
                    projects.every(project => {
                      const assignment = member.projects.get(project.tenantId)
                      return assignment && active(assignment)
                    })} aria-label={'Assign projects for ' + member.username + ' as ' + developerRoleLabel(member.role)}
                    onClick={() => showDraft({ username: member.username, role: member.role })}>Assign projects</button>
                </div>}</th>
                <td data-project="Role" role="cell"><div>{developerRoleLabel(member.role)}</div></td>
                {projects.map(project => {
                  const assignment = member.projects.get(project.tenantId)
                  return <td key={project.tenantId} data-project={project.name} role="cell"><div>{assignment ? <>
                    <strong>{assignment.status}</strong>
                    {assignment.endsAt && <small>Ends {date.format(new Date(assignment.endsAt))}</small>}
                    {isDeveloperStaff(assignment.role) && active(assignment) && <button type="button" className="secondary portfolio-link"
                      disabled={busy} aria-label={'Revoke ' + assignment.username + ' access to ' + project.name}
                      onClick={() => showConfirmation({ project, assignment })}>Revoke access</button>}
                  </> : '—'}</div></td>
                })}
              </tr>)}</tbody>
          </table>
        </div>}
    </section>}
    {pending.length > 0 && <section className="office-card portfolio-table-card" aria-label="Pending team invitations">
      <div className="portfolio-table-heading"><h2>Pending invitations</h2></div>
      <ul className="invites">{pending.map(({ project, invitation }) => <li key={invitation.id}>
        <div><strong>{invitation.username}</strong><small>{project.name} · {developerRoleLabel(invitation.role)}</small>
          <small>Expires {date.format(new Date(invitation.expiresAt))}</small></div>
        <button className="secondary" type="button" disabled={busy}
          aria-label={'Cancel invitation for ' + invitation.username + ' to ' + project.name}
          onClick={() => showConfirmation({ project, invitation })}>Cancel invitation</button>
      </li>)}</ul>
    </section>}
    {issued.length > 0 && <section className="office-card portfolio-table-card" aria-label="Invitation links">
      <div className="portfolio-table-heading"><h2>Invitation links</h2></div>
      <p>Share each link privately with the intended account. The recipient accepts each project separately.</p>
      <ul className="invites invite-links">{issued.map(invite => {
        const link = location.origin + location.pathname + '#tenant=' + invite.tenantId + '&invite=' + invite.id + '&token=' + invite.token
        return <li key={invite.id}><label className="field">{invite.projectName}<input readOnly value={link} /></label>
          <button type="button" className="secondary" onClick={() => void run(async () => {
            await navigator.clipboard.writeText(link); setStatus('Link copied.')
          })}>Copy link</button></li>
      })}</ul>
      <button type="button" className="secondary" onClick={() => setIssued([])}>Hide links</button>
    </section>}
    {draft && <TeamDialog title={draft.username ? 'Assign projects' : 'Invite team member'} busy={busy}
      onClose={() => setDraft(undefined)}>
      <form onSubmit={event => {
        event.preventDefault()
        const fields = new FormData(event.currentTarget)
        void run(async () => {
          const links = await post<Issued[]>(path + '/invitations',
            { username: fields.get('username'), role: fields.get('role'), projects: fields.getAll('projects') })
          setIssued(links)
          setDraft(undefined)
          setStatus(links.length === 1 ? 'Invitation created.' : 'Invitations created.')
          await refresh().catch(cause => setError(describe(cause)))
        }, true)
      }}>
        <label className="field">Account username<input name="username" required minLength={3} maxLength={64}
          defaultValue={draft.username} readOnly={Boolean(draft.username)} /></label>
        {draft.role ? <><p>{developerRoleLabel(draft.role)}</p><input type="hidden" name="role" value={draft.role} /></> :
          <label className="field"><span>Staff role</span><select name="role" required defaultValue="">
            <option value="" disabled>Choose a role</option>
            {Object.entries(developerStaffRoles).map(([role, label]) => <option key={role} value={role}>{label}</option>)}
          </select></label>}
        <fieldset className="vendor-document-editor"><legend>Projects</legend>
          {available.map(project => <label className="check" key={project.tenantId}>
            <input type="checkbox" name="projects" value={project.tenantId} /> {project.name}</label>)}
        </fieldset>
        {formError && <p className="message error" role="alert">{formError}</p>}
        <div className="actions"><button type="submit" disabled={busy || available.length === 0}>Create invitations</button>
          <button type="button" className="secondary" disabled={busy} onClick={() => setDraft(undefined)}>Cancel</button></div>
      </form>
    </TeamDialog>}
    {confirmation && <TeamDialog title={'assignment' in confirmation ? 'Revoke project access' : 'Cancel project invitation'} busy={busy}
      onClose={() => setConfirmation(undefined)}>
      <p>{'assignment' in confirmation ? confirmation.assignment.username : confirmation.invitation.username} · {confirmation.project.name}</p>
      {formError && <p className="message error" role="alert">{formError}</p>}
      <div className="actions"><button type="button" disabled={busy} onClick={() => void run(async () => {
        const base = '/associations/' + confirmation.project.tenantId
        if ('assignment' in confirmation) {
          const { assignment } = confirmation
          await post(base + '/memberships/' + assignment.userId + '/' + assignment.role + '/revoke', { reason: 'access_revoked' })
          setStatus('Project access revoked.')
        } else {
          await post(base + '/invitations/' + confirmation.invitation.id + '/revoke', {})
          setIssued(current => current.filter(link => link.id !== confirmation.invitation.id))
          setStatus('Project invitation canceled.')
        }
        setConfirmation(undefined)
        await refresh().catch(cause => setError(describe(cause)))
      }, true)}>Confirm</button>
        <button type="button" className="secondary" disabled={busy} onClick={() => setConfirmation(undefined)}>
          {'assignment' in confirmation ? 'Keep access' : 'Keep invitation'}</button></div>
    </TeamDialog>}
  </>
}

function TeamDialog({ title, busy, onClose, children }: { title: string; busy: boolean; onClose: () => void;
  children: React.ReactNode }) {
  const dialog = useRef<HTMLDialogElement>(null)
  useEffect(() => { dialog.current?.showModal() }, [])
  return <dialog ref={dialog} aria-labelledby="team-dialog-title" className="office-card project-dialog"
    onCancel={event => { event.preventDefault(); if (!busy) onClose() }}>
    <h2 id="team-dialog-title">{title}</h2>{children}
  </dialog>
}
