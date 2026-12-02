import { useEffect, useState } from 'react'
import { ApiError, describe, get, post, postFile } from './api'
import { formatCentavos } from './money'

type Value = number | string | boolean
type Setting = { key: string; label: string; kind: string; layer: number; value: Value; warning: string | null;
  minimum: number | null; maximum: number | null }
export type SettingsView = { name: string; canManage: boolean; canApprove: boolean; userId: string; settings: Setting[] }
type Revision = { id: string; key: string; value: Value; reason: string; status: string; proposedBy: string;
  effectiveAt: string | null; decidedBy: string | null; resolutionSha256?: string | null }
type Page = { items: Revision[]; nextCursor: number | null }
type TemplatePreview = { sourceName: string; reviewToken: string;
  changes: { key: string; label: string; layer: number; current: Value; value: Value }[] }
type RetentionPreview = { cutoff: string; passes: number; entries: number; exits: number; openVisits: number }
const retentionKey = 'gate.retention_days'
const isRolePermission = (key: string) => key.startsWith('role_permissions.')
const format = (value: Value, key: string) => {
  if (key === retentionKey) return value === 0 ? 'Off' : `${value} ${value === 1 ? 'day' : 'days'}`
  if (key === 'billing.scheduled_day') return value === 0 ? 'Off' : `Day ${value} of each month`
  if (key === 'billing.monthly_penalty_percent') return value === 0 ? 'Off' : `${value}% per month`
  if (key === 'expenses.treasurer_limit_pesos') return formatCentavos(Number(value) * 100)
  if (typeof value === 'boolean') return isRolePermission(key) ? (value ? 'Allowed' : 'Blocked') : (value ? 'On' : 'Off')
  return String(value)
}
const date = (value: string) => new Date(value).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' })
const reasons: Record<string, string> = {
  routine_update: 'Routine update', board_decision: 'Board decision', policy_change: 'Policy change', correction: 'Correction',
}
const settingGroups = [
  ['billing', 'Billing rules'],
  ['payments', 'Payments'],
  ['expenses', 'Expenses'],
  ['gate', 'Visitor records'],
  ['association', 'Association details'],
  ['transparency', 'Transparency'],
  ['role_permissions', 'Role permissions'],
] as const

export function Settings({ tenant, approvalsOnly = false }: { tenant: string; approvalsOnly?: boolean }) {
  const path = '/associations/' + tenant + '/settings'
  const pendingPath = path + '/history?pendingOnly=true'
  const [view, setView] = useState<SettingsView>()
  const [history, setHistory] = useState<Page>()
  const [pending, setPending] = useState<Page>()
  const [selected, setSelected] = useState<Setting>()
  const [copying, setCopying] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')

  useEffect(() => {
    let mounted = true
    void Promise.all([
      get<SettingsView>(path), approvalsOnly ? undefined : get<Page>(path + '/history'), get<Page>(pendingPath),
    ])
      .then(([current, revisions, waiting]) => {
        if (mounted) { setView(current); setHistory(revisions); setPending(waiting) }
      }).catch(error => { if (mounted) setError(describe(error)) })
    return () => { mounted = false }
  }, [path, pendingPath, approvalsOnly])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setStatus('')
    try { await action() } catch (error) { setError(describe(error)) } finally { setBusy(false) }
  }

  async function refresh() {
    const [current, revisions, waiting] = await Promise.all([
      get<SettingsView>(path), approvalsOnly ? undefined : get<Page>(path + '/history'), get<Page>(pendingPath),
    ])
    setView(current)
    setHistory(revisions)
    setPending(waiting)
  }

  const label = (key: string) => view?.settings.find(setting => setting.key === key)?.label ?? key

  async function decide(revision: Revision, approved: boolean, resolution?: File) {
    const versionPath = path + '/versions/' + revision.id
    await run(async () => {
      if (resolution) {
        if (resolution.size > 5 * 1024 * 1024) throw new ApiError(400, 'settings.resolution_too_large')
        await postFile(versionPath + '/approval-with-resolution', resolution, 'application/pdf')
      } else {
        await post(versionPath + '/decision', { approved })
      }
      setPending(current => current && { ...current, items: current.items.filter(item => item.id !== revision.id) })
      setStatus(approved ? 'Change approved.' : 'Change declined.')
      await refresh()
    })
  }

  const pendingList = pending && <section className={approvalsOnly ? 'office-card review-panel' : undefined}>
    <h2>{approvalsOnly ? 'Setting changes' : 'Pending approval'}</h2>
    {pending.items.length === 0 ? <p>No setting changes awaiting approval.</p> : <ul className="invites">
      {pending.items.map(revision => <li key={revision.id}>
        <div><strong>{label(revision.key)} · {format(revision.value, revision.key)}</strong>
          <small>{reasons[revision.reason]} · {revision.effectiveAt ? date(revision.effectiveAt) : 'On approval'}</small>
          <small>{view?.settings.find(setting => setting.key === revision.key)?.warning}</small>
          {revision.proposedBy === view?.userId && <small>Waiting for another officer.</small>}
          {approvalsOnly && revision.key === retentionKey && Number(revision.value) > 0 &&
            <GateRetentionPreview path={path} days={Number(revision.value)} fixed />}
        </div>
        {approvalsOnly && view?.canApprove && revision.proposedBy !== view.userId && <form className="resolution-form"
          onSubmit={event => {
            event.preventDefault()
            const resolution = new FormData(event.currentTarget).get('resolution')
            void decide(revision, true, resolution instanceof File && resolution.name ? resolution : undefined)
          }}>
          <label className="field">Board resolution (optional PDF, up to 5 MB)
            <input name="resolution" type="file" accept=".pdf,application/pdf" disabled={busy} />
          </label>
          <div className="actions">
            <button type="button" className="secondary" disabled={busy} onClick={() => void decide(revision, false)}>Decline</button>
            <button type="submit" disabled={busy}>Approve</button>
          </div>
        </form>}
      </li>)}
    </ul>}
    {pending.nextCursor != null && <button className="secondary" type="button" disabled={busy} onClick={() => void run(async () => {
      const more = await get<Page>(pendingPath + '&before=' + pending.nextCursor)
      setPending({ ...more, items: [...pending.items, ...more.items] })
    })}>Load more pending changes</button>}
  </section>

  if (approvalsOnly) return <>
    <div className="office-heading"><h1>Approvals</h1><p>Review association decisions that require a second authorized officer.</p></div>
    {error && <p className="message error" role="alert">{error}</p>}
    {status && <p className="message" role="status">{status}</p>}
    {!view && !error && <p role="status">Loading setting changes…</p>}
    {view && (view.canApprove ? <div className="review-panels">
      {pendingList}
      <section className="office-card review-panel"><h2>Expenses above the limit</h2>
        <p className="dashboard-empty">Expense approvals will appear here when expense tracking is available.</p>
      </section>
    </div> : <p>You need approval permission to open this queue.</p>)}
    {(view?.canApprove || error) && <button className="secondary review-refresh" type="button" disabled={busy}
      onClick={() => void run(refresh)}>Refresh approvals</button>}
  </>

  return <>
    <div className="office-heading"><h1>Settings</h1><p>Manage association rules and review changes that require approval.</p></div>
    {view && <>
      <p>{view.name}</p>
      {view.canManage && !copying && <button className="secondary" type="button" disabled={busy} onClick={() => {
        setSelected(undefined); setCopying(true); setStatus(''); setError('')
      }}>Copy settings from a template</button>}
      {view.canManage && copying && <SettingsTemplateCopy path={path} busy={busy} run={run}
        onCancel={() => setCopying(false)} onCopied={async (changes) => {
          const pendingCount = changes.filter(change => change.status === 'pending').length
          setCopying(false)
          setStatus(`${changes.length} ${changes.length === 1 ? 'setting copied' : 'settings copied'}.` +
            (pendingCount > 0 ? ` Waiting for approval on ${pendingCount}.` : ''))
          await refresh()
        }} />}
      <div className="settings-groups">{[
        ...settingGroups.map(([prefix, heading]) => ({
          heading, entries: view.settings.filter(setting => setting.key.startsWith(prefix + '.')),
        })),
        { heading: 'Other settings', entries: view.settings.filter(setting =>
          !settingGroups.some(([prefix]) => setting.key.startsWith(prefix + '.'))) },
      ].map(({ heading, entries }) =>
        entries.length > 0 && <section className="office-card" key={heading}>
          <h2>{heading}</h2>
          <ul className="invites">
            {entries.map(setting => <li key={setting.key}>
              <div><strong>{setting.label}</strong><small>{format(setting.value, setting.key)}</small></div>
              {view.canManage && <button type="button" className="secondary" disabled={busy}
                onClick={() => { setCopying(false); setSelected(setting); setStatus(''); setError('') }}>Change</button>}
            </li>)}
          </ul>
          {entries.filter(setting => setting.key === retentionKey).map(setting =>
            <GateRetentionPreview key={path + ':' + setting.value} path={path} days={Number(setting.value) || 365} />)}
        </section>
      )}</div>
    </>}
    {!view && !error && <p role="status">Loading settings…</p>}
    {selected && <form key={selected.key} onSubmit={event => {
      event.preventDefault()
      const data = new FormData(event.currentTarget)
      const effective = String(data.get('effectiveAt'))
      const raw = String(data.get('value'))
      const value = selected.kind === 'boolean' ? raw === 'true' : selected.kind === 'integer' ? Number(raw) : raw
      void run(async () => {
        const result = await post<Revision>(path + '/' + selected.key,
          { value, reason: data.get('reason'), effectiveAt: effective ? new Date(effective).toISOString() : null }, 'PUT')
        setSelected(undefined)
        setStatus(result.status === 'pending' ? 'Change submitted for approval.' :
          result.status === 'scheduled' ? 'Change scheduled.' : 'Setting updated.')
        await refresh()
      })
    }}>
      <h2>{selected.label}</h2>
      {selected.warning && <p className="message">{selected.warning} A second authorized officer must approve the change.</p>}
      <div className="field">
        <label htmlFor="setting-value">New value</label>
        {selected.kind === 'integer'
          ? <input id="setting-value" type="number" name="value" required step={1}
            min={selected.minimum ?? undefined} max={selected.maximum ?? undefined} defaultValue={Number(selected.value)} />
          : <select id="setting-value" name="value" defaultValue={String(selected.value)}>
              {selected.kind === 'boolean' ? <><option value="false">{format(false, selected.key)}</option>
                <option value="true">{format(true, selected.key)}</option></>
                : <><option value="Lot">Lot</option><option value="Unit">Unit</option></>}
            </select>}
      </div>
      <div className="field">
        <label htmlFor="setting-reason">Reason</label>
        <select id="setting-reason" name="reason" required defaultValue="">
          <option value="" disabled>Select a reason</option>
          {Object.entries(reasons).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
        </select>
      </div>
      <label className="field">Effective time (optional, local time)<input type="datetime-local" name="effectiveAt" /></label>
      <div className="actions">
        <button disabled={busy}>{selected.layer === 3 ? 'Submit for approval' : 'Save change'}</button>
        <button className="secondary" type="button" disabled={busy} onClick={() => setSelected(undefined)}>Cancel</button>
      </div>
    </form>}
    {error && <p className="message error" role="alert">{error}</p>}
    {status && <p className="message" role="status">{status}</p>}
    {!!pending?.items.length && pendingList}
    {history && <>
      <h2>Change history</h2>
      {history.items.length === 0 ? <p>No settings changes yet.</p> : <ul className="invites">
        {history.items.map(revision => <li key={revision.id}><div>
          <strong>{label(revision.key)} · {format(revision.value, revision.key)}</strong>
          <small>{reasons[revision.reason]} · {revision.status}{revision.effectiveAt ? ' · ' + date(revision.effectiveAt) : ''}</small>
        </div>{revision.resolutionSha256 &&
          <a className="resolution-link" href={'/api/v1' + path + '/versions/' + revision.id + '/resolution'}
            download="board-resolution.pdf">Download board resolution</a>}</li>)}
      </ul>}
      {history.nextCursor !== null && <button className="secondary" type="button" disabled={busy} onClick={() => void run(async () => {
        const more = await get<Page>(path + '/history?before=' + history.nextCursor)
        setHistory({ ...more, items: [...history.items, ...more.items] })
      })}>Load more changes</button>}
    </>}
  </>
}

function GateRetentionPreview({ path, days, fixed = false }: { path: string; days: number; fixed?: boolean }) {
  const [preview, setPreview] = useState<RetentionPreview>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  return <form className="gate-retention-preview" onSubmit={async event => {
    event.preventDefault()
    const duration = fixed ? days : Number(new FormData(event.currentTarget).get('days'))
    setBusy(true)
    setPreview(undefined)
    setError('')
    try { setPreview(await get<RetentionPreview>(path + '/gate-retention-preview?days=' + duration)) }
    catch (error) { setError(describe(error)) }
    finally { setBusy(false) }
  }}>
    {!fixed && <label className="field">Days to preview
      <input name="days" type="number" required min={1} max={3650} step={1} defaultValue={days}
        disabled={busy} onChange={() => { setPreview(undefined); setError('') }} />
    </label>}
    <button className="secondary" disabled={busy}>{busy ? 'Checking visitor records…' : 'Preview retention'}</button>
    {error && <p className="message error" role="alert">{error}</p>}
    {preview && <div className="message" role="status">
      <p>Cutoff at midnight Philippine time on {new Intl.DateTimeFormat(undefined, {
        dateStyle: 'medium', timeZone: 'Asia/Manila',
      }).format(new Date(preview.cutoff))}.</p>
      <p>Eligible for removal · {preview.passes} passes, {preview.entries} entries, {preview.exits} exits.</p>
      <p>Older open visits kept · {preview.openVisits}.</p>
    </div>}
  </form>
}

function SettingsTemplateCopy({ path, busy, run, onCopied, onCancel }: { path: string; busy: boolean;
  run: (action: () => Promise<void>) => Promise<void>; onCopied: (changes: Revision[]) => Promise<void>; onCancel: () => void }) {
  const [template, setTemplate] = useState('hoa')
  const [sourceId, setSourceId] = useState('')
  const [preview, setPreview] = useState<TemplatePreview>()
  const [selectedKeys, setSelectedKeys] = useState<string[]>([])
  const source = template === 'association' ? { sourceAssociationId: sourceId.trim() } : { template }

  return <section>
    <h2>Copy settings from a template</h2>
    <form onSubmit={event => {
      event.preventDefault()
      setPreview(undefined)
      setSelectedKeys([])
      void run(async () => setPreview(await post<TemplatePreview>(path + '/templates/preview', source)))
    }}>
      <label className="field">Template source<select value={template} disabled={busy}
        onChange={event => { setTemplate(event.target.value); setPreview(undefined) }}>
        <option value="hoa">HOA defaults</option>
        <option value="condominium">Condominium defaults</option>
        <option value="association">Another association</option>
      </select></label>
      {template === 'association' && <label className="field">Source association UUID<input required value={sourceId}
        disabled={busy} onChange={event => { setSourceId(event.target.value); setPreview(undefined) }} /></label>}
      <div className="actions">
        <button disabled={busy}>Review template</button>
        <button className="secondary" type="button" disabled={busy} onClick={onCancel}>Cancel copy</button>
      </div>
    </form>
    {preview && <>
      <h3>Differences from {preview.sourceName}</h3>
      {preview.changes.length === 0 ? <p>All current settings match this template.</p> : <form onSubmit={event => {
        event.preventDefault()
        const data = new FormData(event.currentTarget)
        const effective = String(data.get('effectiveAt'))
        void run(async () => onCopied(await post<Revision[]>(path + '/templates/copy', {
          ...source, reviewToken: preview.reviewToken, keys: selectedKeys, reason: data.get('reason'),
          effectiveAt: effective ? new Date(effective).toISOString() : null,
        })))
      }}>
        <ul className="invites">{preview.changes.map(change => <li key={change.key}>
          <label className="check"><input type="checkbox" disabled={busy} checked={selectedKeys.includes(change.key)}
            onChange={event => setSelectedKeys(keys => event.target.checked ? [...keys, change.key] : keys.filter(key => key !== change.key))} />
            <span><strong>{change.label}</strong><small>{format(change.current, change.key)} → {format(change.value, change.key)}</small>
              {change.layer === 3 && <small>Requires another officer's approval</small>}</span>
          </label>
        </li>)}</ul>
        <label className="field">Copy reason<select name="reason" required defaultValue="">
          <option value="" disabled>Select a reason</option>
          {Object.entries(reasons).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
        </select></label>
        <label className="field">Effective time (optional, local time)<input type="datetime-local" name="effectiveAt" /></label>
        <button disabled={busy || selectedKeys.length === 0}>Copy selected settings</button>
      </form>}
    </>}
  </section>
}
