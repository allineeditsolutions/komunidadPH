import { useEffect, useState } from 'react'
import { describe, get } from './api'
import { formatCentavos } from './money'

type ExceptionItem = { sequence: number; recordedAt: string; category: string; kind: string; unitCode: string | null;
  amountCentavos: number | null; settingKey: string | null; effectiveAt: string | null }
type Page = { items: ExceptionItem[]; nextCursor: number | null; through: number }
const labels: Record<string, string> = {
  dues_waived: 'Dues waived', dues_reversed: 'Dues reversed', penalty_waived: 'Penalty waived', penalty_corrected: 'Penalty corrected',
  payment_reversed: 'Office payment reversed', deposit_corrected: 'Verified deposit corrected', deposit_rejected: 'Deposit rejected',
  setting_approved: 'Setting approved', setting_rejected: 'Setting rejected',
}
const recordedTime = new Intl.DateTimeFormat('en-PH', { timeZone: 'Asia/Manila', dateStyle: 'medium', timeStyle: 'short' })

export function FinanceExceptions({ path }: { path: string }) {
  const [filters, setFilters] = useState({ category: 'all', from: '', to: '' })
  const [page, setPage] = useState<Page>()
  const [loading, setLoading] = useState(false)
  const [more, setMore] = useState(false)
  const [error, setError] = useState('')
  const query = new URLSearchParams({ category: filters.category })
  if (filters.from) query.set('from', filters.from)
  if (filters.to) query.set('to', filters.to)
  const listPath = path + '/exceptions?' + query.toString()

  useEffect(() => {
    let mounted = true
    setLoading(true)
    setError('')
    setPage(undefined)
    void get<Page>(listPath).then(value => { if (mounted) setPage(value) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
      .finally(() => { if (mounted) setLoading(false) })
    return () => { mounted = false }
  }, [filters, listPath])

  return <>
      <form className="opening-upload" onSubmit={event => {
        event.preventDefault()
        const form = new FormData(event.currentTarget)
        setFilters({ category: String(form.get('category')), from: String(form.get('from')), to: String(form.get('to')) })
      }}>
        <div className="field">
          <label htmlFor="exception-category">Exception type</label>
          <select name="category" id="exception-category" defaultValue={filters.category} disabled={more}>
            <option value="all">All exceptions</option><option value="waivers">Waivers</option>
            <option value="reversals">Reversals and corrections</option><option value="rejected-deposits">Rejected deposits</option>
            <option value="settings">Settings decisions</option>
          </select>
        </div>
        <label className="field">From<input type="date" name="from" defaultValue={filters.from} disabled={more} /></label>
        <label className="field">Through<input type="date" name="to" defaultValue={filters.to} disabled={more} /></label>
        <button type="submit" disabled={more}>Apply filters</button>
      </form>
      {loading && <p role="status">Loading exceptions…</p>}
      {error && <p className="message error" role="alert">{error}</p>}
      {page?.items.length === 0 && <p>No exceptions match these filters.</p>}
      {!!page?.items.length && <div className="audit-table-wrap" role="region" aria-label="Recorded exceptions" tabIndex={0}>
        <table className="statement-table">
          <thead><tr><th scope="col">Recorded (PH time)</th><th scope="col">Event</th><th scope="col">Unit or setting</th>
            <th scope="col">Amount</th><th scope="col">Audit sequence</th></tr></thead>
          <tbody>{page.items.map(item => <tr key={item.sequence}>
            <td><time dateTime={item.recordedAt}>{recordedTime.format(new Date(item.recordedAt))}</time></td>
            <td>{labels[item.kind] ?? item.kind}</td>
            <td>{item.unitCode ?? item.settingKey ?? '—'}
              {item.effectiveAt && <small>Effective {recordedTime.format(new Date(item.effectiveAt))}</small>}</td>
            <td>{item.amountCentavos == null ? '—' : formatCentavos(item.amountCentavos)}</td><td>{item.sequence}</td>
          </tr>)}</tbody>
        </table>
      </div>}
      {page?.nextCursor != null && <button className="secondary review-refresh" type="button" disabled={more}
        onClick={async () => {
          setMore(true)
          setError('')
          try {
            const next = await get<Page>(listPath + '&before=' + page.nextCursor + '&through=' + page.through)
            setPage({ ...next, items: [...page.items, ...next.items] })
          } catch (cause) { setError(describe(cause)) } finally { setMore(false) }
        }}>Load more exceptions</button>}
  </>
}
