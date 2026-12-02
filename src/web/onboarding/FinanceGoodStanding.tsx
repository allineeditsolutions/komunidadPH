import { useEffect, useState } from 'react'
import { describe, get } from './api'

type GoodStandingReport = { asOf: string; totalUnits: number; unitCodes: string[] }
const date = new Intl.DateTimeFormat('en-PH', { dateStyle: 'long', timeZone: 'UTC' })

export function FinanceGoodStanding({ path }: { path: string }) {
  const [report, setReport] = useState<GoodStandingReport>()
  const [error, setError] = useState('')
  const [search, setSearch] = useState('')

  useEffect(() => {
    let mounted = true
    void get<GoodStandingReport>(path + '/good-standing')
      .then(result => { if (mounted) setReport(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [path])

  if (error) return <p className="message error" role="alert">{error}</p>
  if (!report) return <p role="status">Loading good standing…</p>
  const query = search.trim().toUpperCase()
  const matches = report.unitCodes.filter(code => code.toUpperCase().includes(query))
  return <>
    <p>Financial standing as of {date.format(new Date(report.asOf + 'T00:00:00Z'))} (Philippine date).</p>
    <dl className="statement-summary">
      <div><dt>Units in good financial standing</dt><dd>{report.unitCodes.length} of {report.totalUnits}</dd></div>
    </dl>
    <p>Use the association’s governing rules to confirm voting and quorum eligibility.</p>
    {report.unitCodes.length === 0 ? <p className="dashboard-empty">No units in good financial standing.</p> : <>
      <label className="field">Find a unit code<input type="search" value={search}
        onChange={event => setSearch(event.target.value)} /></label>
      {matches.length === 0 ? <p role="status">No unit codes match your search.</p> :
        <ul className="good-standing-units" aria-label="Units in good financial standing">
          {matches.map(code => <li key={code}>{code}</li>)}
        </ul>}
    </>}
  </>
}
