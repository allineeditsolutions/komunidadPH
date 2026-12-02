import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { describe, downloadReport, get, projectPath } from './api'
import { complianceDate } from './ComplianceCalendar'
import { readinessRequirementLabel } from './DeveloperReadiness'
import { DeveloperBoardReview } from './DeveloperBoardReview'

type Handover = { projectName: string; asOf: string; targetTurnover: string; stage: string; readiness: number;
  counts: { ledgerEntries: number | null; developerAllocations: number | null; units: number;
    ownershipRecords: number | null; accessAssignments: number | null; documents: number | null; auditEvents: number | null; openItems: number };
  openItems: string[]; canExport: boolean; canReviewPackage?: boolean; approvedCutoffAt?: string | null }
const time = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Manila' })
const number = new Intl.NumberFormat('en-PH')

export function DeveloperHandover({ tenant, switcher, onReadiness }: {
  tenant: string; switcher: ReactNode; onReadiness?: () => void
}) {
  const path = projectPath(tenant) + '/handover'
  const [preview, setPreview] = useState<Handover>()
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [status, setStatus] = useState('')
  useEffect(() => {
    let mounted = true
    void get<Handover>(path).then(value => { if (mounted) setPreview(value) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [path])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setStatus('')
    setError('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  const counts = preview?.counts
  const sections: [string, number | null][] = counts ? [
    ['Unit ledger entries', counts.ledgerEntries], ['Developer dues allocations', counts.developerAllocations],
    ['Registered units', counts.units], ['Ownership records', counts.ownershipRecords], ['Unit access assignments', counts.accessAssignments],
    ['Published documents', counts.documents], ['Audit trail events', counts.auditEvents], ['Open items for the board', counts.openItems],
  ] : []
  return <>
    <div className="office-heading selected-project-heading"><div>
      <h1>Handover package</h1>{preview && <p>{preview.projectName}</p>}
    </div>{switcher}</div>
    {error && <p className="message error" role="alert">{error}</p>}
    {status && <p className="message" role="status">{status}</p>}
    {!preview && !error && <p role="status">Loading handover package…</p>}
    {preview && <div className="dashboard-panels">
      <section className="office-card portfolio-table-card" aria-labelledby="handover-contents">
        <h2 id="handover-contents">Package contents</h2>
        <p>Includes the sections your account can access.</p>
        <dl className="handover-counts">{sections.map(([label, count]) => <div key={label}>
          <dt>{label}</dt><dd>{count == null ? 'Restricted' : number.format(count)}</dd>
        </div>)}</dl>
        <p className="handover-preview-time">Preview as of <time dateTime={preview.asOf}>{time.format(new Date(preview.asOf))}</time></p>
        {!preview.canExport && <p className="message">The available package exceeds the export size limit.</p>}
        <div className="actions">
          <button type="button" disabled={busy || !preview.canExport} onClick={() => void run(async () => {
            await downloadReport(path + '/export')
            setStatus('Handover package downloaded.')
          })}>Export handover package</button>
          <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
            setPreview(await get<Handover>(path))
          })}>Refresh preview</button>
        </div>
      </section>
      <section className="office-card portfolio-table-card" aria-labelledby="handover-turnover">
        <h2 id="handover-turnover">Turnover readiness</h2>
        <p><strong>{preview.readiness}% complete</strong></p>
        <progress className="readiness-progress" aria-label="Turnover readiness" max={100} value={preview.readiness} />
        <p>{preview.stage === 'TurnedOver' ? 'Turned over' : preview.approvedCutoffAt
          ? <>Developer access ends <time dateTime={preview.approvedCutoffAt}>{time.format(new Date(preview.approvedCutoffAt))}</time> Philippine time</>
          : <>Target turnover <time dateTime={preview.targetTurnover}>{complianceDate(preview.targetTurnover)}</time></>}</p>
        {preview.openItems.length > 0 ? <ul className="handover-open-items">
          {preview.openItems.map(item => <li key={item}>{readinessRequirementLabel(item)}</li>)}
        </ul> : <p>All checklist items are complete.</p>}
        {onReadiness && <button type="button" className="secondary" onClick={onReadiness}>View turnover checklist</button>}
      </section>
    </div>}
    {preview?.canReviewPackage && <DeveloperBoardReview path={path + '/reviews'}
      onSigned={() => void get<Handover>(path).then(setPreview).catch(cause => setError(describe(cause)))} />}
  </>
}
