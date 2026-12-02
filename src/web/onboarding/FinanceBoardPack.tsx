import { useState } from 'react'
import { describe, downloadReport } from './api'

const philippineMonth = new Intl.DateTimeFormat('en-PH', {
  timeZone: 'Asia/Manila', year: 'numeric', month: '2-digit',
})

export function FinanceBoardPack({ path }: { path: string }) {
  const [downloading, setDownloading] = useState(false)
  const [error, setError] = useState('')
  const [downloaded, setDownloaded] = useState(false)
  const parts = philippineMonth.formatToParts()
  const currentMonth = parts.find(part => part.type === 'year')?.value + '-' + parts.find(part => part.type === 'month')?.value

  return <>
    <p>The PDF includes collections, approved expenses, budget vs actual, and current open items.</p>
    <form className="opening-upload" onSubmit={async event => {
      event.preventDefault()
      const month = String(new FormData(event.currentTarget).get('month'))
      setDownloading(true)
      setDownloaded(false)
      setError('')
      try {
        await downloadReport(path + '/board-pack.pdf?month=' + encodeURIComponent(month + '-01'), 'board-pack-' + month + '.pdf')
        setDownloaded(true)
      } catch (cause) { setError(describe(cause)) } finally { setDownloading(false) }
    }}>
      <label className="field">Reporting month<input type="month" name="month" defaultValue={currentMonth}
        min="2000-01" max={currentMonth} pattern="[0-9]{4}-[0-9]{2}" required disabled={downloading} /></label>
      <button type="submit" disabled={downloading}>{downloading ? 'Generating…' : 'Download PDF'}</button>
    </form>
    {downloaded && <p role="status">Board pack downloaded.</p>}
    {error && <p className="message error" role="alert">{error}</p>}
  </>
}
