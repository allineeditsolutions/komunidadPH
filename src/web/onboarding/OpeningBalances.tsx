import { useEffect, useState } from 'react'
import { ApiError, describe, get, post, postFile } from './api'
import { formatCentavos } from './money'

type Balance = { id: string; unitCode: string; sourceRow: number; asOf: string; amountCentavos: number;
  status: 'pending' | 'posted' | 'flagged'; flagReason: string | null }
type Page = { items: Balance[]; nextCursor: number | null }
type ImportResult = { rowCount: number; totalCentavos: number; issues: { row: number; code: string }[] }
const workbookType = 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'
const statuses = { pending: 'Awaiting sign-off', posted: 'Posted', flagged: 'Flagged' }
const issueLabels: Record<string, string> = {
  'import.invalid_workbook': 'Excel could not be read. Save the file as .xlsx and try again.',
  'import.single_worksheet_required': 'Use one worksheet for opening balances.',
  'import.invalid_header': 'Use the headers Unit code and Opening balance (PHP) in columns A and B.',
  'import.invalid_columns': 'Enter a unit code and a literal amount in columns A and B.',
  'import.invalid_unit_code': 'Enter a valid unit code.',
  'import.invalid_amount': 'Enter an amount in pesos with up to two decimal places.',
  'import.empty': 'Add at least one unit and its opening balance.',
  'import.too_many_rows': 'Keep each workbook to 1,000 balance rows.',
  'import.unknown_unit': 'This unit code was not found in the association.',
  'import.duplicate_unit': 'Enter each unit only once per workbook.',
  'import.unit_already_staged': 'This unit already has a pending or posted opening balance.',
}

export function OpeningBalances({ tenant, canSignOff }: { tenant: string; canSignOff: boolean }) {
  const base = '/associations/' + tenant
  const [pendingOnly, setPendingOnly] = useState(true)
  const [page, setPage] = useState<Page>()
  const [result, setResult] = useState<ImportResult>()
  const [selected, setSelected] = useState<Balance>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [loading, setLoading] = useState(true)
  const path = base + '/opening-balances?pendingOnly=' + pendingOnly

  useEffect(() => {
    let alive = true
    void get<Page>(path).then(response => { if (alive) setPage(response) })
      .catch(cause => { if (alive) setError(describe(cause)) })
      .finally(() => { if (alive) setLoading(false) })
    return () => { alive = false }
  }, [path])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setNotice('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  async function decide(row: Balance, approved: boolean, reason: FormDataEntryValue | null) {
    await run(async () => {
      const decided = await post<Balance>(base + '/opening-balances/' + row.id + '/sign-off', { approved, reason })
      setPage(current => current && { ...current, items: current.items.flatMap(item =>
        item.id !== row.id ? [item] : pendingOnly ? [] : [decided]) })
      setSelected(undefined)
      setNotice(approved ? 'Opening balance posted.' : 'Opening balance flagged.')
      setPage(await get<Page>(path))
    })
  }

  return <>
    <div className="office-heading"><h1>Opening balances</h1><p>Import balances for existing units and review each row before posting.</p></div>
    <div className="review-panels">
      <section className="office-card review-panel">
        <h2>Import from Excel</h2>
        <p>Use one row per unit. Enter amounts in PHP. Use a negative amount for credit and zero for a settled unit.</p>
        <p><a className="resolution-link" href={import.meta.env.BASE_URL + 'opening-balances-template.xlsx'} download>Download the Excel template</a></p>
        <form className="opening-upload" onSubmit={event => {
          event.preventDefault()
          const form = event.currentTarget
          const data = new FormData(form)
          const workbook = data.get('workbook')
          void run(async () => {
            setResult(undefined)
            if (!(workbook instanceof File) || !workbook.name.toLowerCase().endsWith('.xlsx')) throw new ApiError(400, 'import.invalid_workbook')
            if (workbook.size > 2 * 1024 * 1024) throw new ApiError(413, 'import.file_too_large')
            const response = await postFile<ImportResult>(base + '/imports?asOf=' + encodeURIComponent(String(data.get('asOf'))),
              workbook, workbookType)
            setResult(response)
            if (!response.issues.length) {
              form.reset()
              setPage(await get<Page>(path))
            }
          })
        }}>
          <label className="field">Balance date<input name="asOf" type="date" required /></label>
          <label className="field">Excel workbook<input name="workbook" type="file" accept=".xlsx" required /></label>
          <button disabled={busy || loading}>Validate and stage</button>
        </form>
        {result && (result.issues.length ? <div className="message error" role="alert">
          <strong>Fix these issues and upload again.</strong>
          <ul>{result.issues.map((issue, index) => <li key={index}>
            {issue.row > 0 && `Row ${issue.row} · `}{issueLabels[issue.code] ?? issue.code}
          </li>)}</ul>
        </div> : <p className="message" role="status">
          {result.rowCount} {result.rowCount === 1 ? 'balance' : 'balances'} staged for sign-off · {formatCentavos(result.totalCentavos)}
        </p>)}
      </section>
      <section className="office-card review-panel">
        <h2>Unit review</h2>
        <label className="check"><input type="checkbox" checked={pendingOnly} disabled={busy} onChange={event => {
          setLoading(true)
          setPage(undefined)
          setSelected(undefined)
          setError('')
          setPendingOnly(event.target.checked)
        }} />Awaiting sign-off only</label>
        {loading && <p role="status">Loading opening balances…</p>}
        {page && (page.items.length ? <ul className="invites">
          {page.items.map(row => <li key={row.id}>
            <div><strong>{row.unitCode} · {formatCentavos(row.amountCentavos)}</strong>
              <small>{row.asOf} · {statuses[row.status]} · Workbook row {row.sourceRow}</small>
              {row.flagReason && <small>{row.flagReason}</small>}
            </div>
            {canSignOff && row.status === 'pending' && <button className="secondary" type="button" disabled={busy}
              onClick={() => setSelected(row)}>Review {row.unitCode}</button>}
          </li>)}
        </ul> : <p>{pendingOnly ? 'No balances awaiting sign-off.' : 'No opening balances imported.'}</p>)}
        {selected && <form className="message" key={selected.id} onSubmit={event => {
          event.preventDefault()
          void decide(selected, false, new FormData(event.currentTarget).get('reason'))
        }}>
          <strong>Review {selected.unitCode} · {formatCentavos(selected.amountCentavos)} as of {selected.asOf}</strong>
          <label className="field">Reason for flagging<input name="reason" maxLength={240} required /></label>
          <div className="actions">
            <button type="button" disabled={busy} onClick={() => void decide(selected, true, null)}>Sign off and post</button>
            <button type="submit" className="secondary" disabled={busy}>Flag balance</button>
            <button type="button" className="secondary" disabled={busy} onClick={() => setSelected(undefined)}>Cancel</button>
          </div>
        </form>}
        {error && <p className="message error" role="alert">{error}</p>}
        {notice && <p className="message" role="status">{notice}</p>}
        {page?.nextCursor != null && <button className="secondary" type="button" disabled={busy} onClick={() => void run(async () => {
          const next = await get<Page>(path + '&after=' + page.nextCursor)
          setPage({ ...next, items: [...page.items, ...next.items] })
        })}>Load more balances</button>}
      </section>
    </div>
  </>
}
