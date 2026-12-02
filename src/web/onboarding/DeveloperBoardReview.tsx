import { useEffect, useState } from 'react'
import { describe, downloadReport, get, post } from './api'
import { complianceDate } from './ComplianceCalendar'

type Review = { id: string; preparedAt: string; snapshotAt: string; readiness: number; openItems: number; archiveSha256: string;
  approvedOn: string | null; boardResolution: string | null; presidentId: string | null; treasurerId: string | null;
  presidentSignedAt: string | null; treasurerSignedAt: string | null; cutoffAt: string | null }
type Page = { canPin: boolean; canDownload: boolean; canCertify: boolean; signAs: 'President' | 'Treasurer' | null;
  asOf: string; items: Review[]; nextCursor: number | null }
const time = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Manila' })
const uuidPattern = '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}'
const timestamp = (value: string) => time.format(new Date(value))

export function DeveloperBoardReview({ path, onSigned }: { path: string; onSigned: () => void }) {
  const [page, setPage] = useState<Page>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')
  const [certifying, setCertifying] = useState(false)
  const [signing, setSigning] = useState(false)
  const [pinId, setPinId] = useState<string>()

  useEffect(() => {
    let active = true
    void get<Page>(path).then(value => { if (active) setPage(value) })
      .catch(cause => { if (active) setError(describe(cause)) })
    return () => { active = false }
  }, [path])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setStatus('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }
  const latest = page?.items[0]
  const refresh = async () => setPage(await get<Page>(path))

  return <section className="office-card portfolio-table-card handover-actions" aria-labelledby="board-review-heading">
    <div className="portfolio-table-heading"><h2 id="board-review-heading">Incoming board review</h2>
      {page?.canPin && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
        const id = pinId ?? crypto.randomUUID()
        setPinId(id)
        await post(path, { id })
        setPinId(undefined); setCertifying(false); setSigning(false)
        await refresh()
        setStatus('Board package saved.')
      })}>{latest ? 'Pin a new package' : 'Pin package for review'}</button>}
    </div>
    {error && <p className="message error" role="alert">{error}</p>}
    {status && <p className="message" role="status">{status}</p>}
    {!page && !error && <p role="status">Loading board review…</p>}
    {page && !latest && <p>Pin a package so both officers can review the same project records.</p>}
    {page && latest && <>
      <p>Package saved <time dateTime={latest.preparedAt}>{timestamp(latest.preparedAt)}</time> · {latest.readiness}% ready</p>
      <p className="board-package-hash"><strong>SHA-256</strong> <code>{latest.archiveSha256}</code></p>
      {latest.cutoffAt && <p className="message">
        {Date.parse(latest.cutoffAt) <= Date.parse(page.asOf) ? 'Developer access ended' : 'Developer access ends'}{' '}
        <time dateTime={latest.cutoffAt}>{timestamp(latest.cutoffAt)}</time> Philippine time.
      </p>}
      {latest.approvedOn && <dl className="handover-counts">
        <div><dt>Approved turnover date</dt><dd>{complianceDate(latest.approvedOn)}</dd></div>
        <div><dt>Board resolution</dt><dd>{latest.boardResolution}</dd></div>
        <div><dt>President</dt><dd>{latest.presidentSignedAt ? 'Signed ' + timestamp(latest.presidentSignedAt) : 'Awaiting signature'}</dd></div>
        <div><dt>Treasurer</dt><dd>{latest.treasurerSignedAt ? 'Signed ' + timestamp(latest.treasurerSignedAt) : 'Awaiting signature'}</dd></div>
      </dl>}
      {latest.openItems > 0 && <p>Complete all nine checklist items and pin the completed package for sign-off.</p>}
      <div className="actions">
        {page.canDownload && <button type="button" className="secondary" disabled={busy}
          onClick={() => void run(() => downloadReport(path + '/' + latest.id + '/download'))}>Download saved package</button>}
        {page.canCertify && !certifying && <button type="button" disabled={busy} onClick={() => setCertifying(true)}>Verify board signatories</button>}
        {page.signAs && !signing && <button type="button" disabled={busy} onClick={() => setSigning(true)}>Sign as {page.signAs.toLowerCase()}</button>}
      </div>
      {certifying && page.canCertify && <form className="readiness-edit" onSubmit={event => {
        event.preventDefault()
        const values = new FormData(event.currentTarget)
        void run(async () => {
          await post(path + '/' + latest.id + '/certification', Object.fromEntries(values), 'PUT')
          setCertifying(false)
          await refresh()
          setStatus('Board signatories verified.')
        })
      }}>
        <label className="field">President’s member ID<input name="presidentId" required pattern={uuidPattern} /></label>
        <label className="field">Treasurer’s member ID<input name="treasurerId" required pattern={uuidPattern} /></label>
        <label className="field">Board resolution reference<input name="boardResolution" maxLength={200} required /></label>
        <label className="field">Approved turnover date<input name="approvedOn" type="date" min="1900-01-01" max="9998-12-31" required /></label>
        <small>Access ends at the later of the second signature and the start of the approved date in Philippine time.</small>
        <div className="actions"><button disabled={busy}>Save verification</button>
          <button className="secondary" type="button" disabled={busy} onClick={() => setCertifying(false)}>Cancel</button></div>
      </form>}
      {signing && page.signAs && <form className="readiness-edit" onSubmit={event => {
        event.preventDefault()
        void run(async () => {
          await post(path + '/' + latest.id + '/sign', { archiveSha256: latest.archiveSha256 })
          setSigning(false)
          await refresh()
          setStatus('Signature recorded.')
          onSigned()
        })
      }}>
        {(latest.presidentSignedAt || latest.treasurerSignedAt) && <p>This signature sets the developer access cutoff to the later of now and the start of the approved date in Philippine time.</p>}
        <label className="check"><input type="checkbox" required /> I reviewed and approve this saved package.</label>
        <div className="actions"><button disabled={busy}>Confirm signature</button>
          <button type="button" className="secondary" disabled={busy} onClick={() => setSigning(false)}>Cancel</button></div>
      </form>}
      {page.items.length > 1 && <details className="handover-actions">
        <summary>Earlier packages</summary>
        <ul className="readiness-list">{page.items.slice(1).map(item => <li className="readiness-item" key={item.id}>
          <div className="readiness-item-heading"><span>{timestamp(item.preparedAt)} · {item.readiness}% ready</span>
            {page.canDownload && <button className="secondary" type="button" disabled={busy} onClick={() =>
              void run(() => downloadReport(path + '/' + item.id + '/download'))}>Download</button>}</div>
        </li>)}</ul>
      </details>}
      {page.nextCursor && <button className="secondary handover-actions" type="button" disabled={busy} onClick={() => void run(async () => {
        const prior = await get<Page>(path + '?before=' + page.nextCursor)
        setPage({ ...page, items: [...page.items, ...prior.items], nextCursor: prior.nextCursor })
      })}>Show earlier packages</button>}
    </>}
  </section>
}
