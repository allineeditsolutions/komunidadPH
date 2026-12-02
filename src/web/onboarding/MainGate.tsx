import { lazy, Suspense, useEffect, useState } from 'react'
import { ApiError, describe, get, post } from './api'
const GateScanner = lazy(() => import('./GateScanner'))

type GatePass = { passId: string; visitorName: string; unitCode: string; startsAt: string; endsAt: string; entriesLeft: number }
type Entry = { passId: string; visitorName: string; unitCode: string; enteredAt: string; exitedAt: string | null }
type EntryPage = { date: string; items: Entry[]; nextCursor: number | null }
const phTime = new Intl.DateTimeFormat('en-PH', { timeStyle: 'short', timeZone: 'Asia/Manila' })
const phDateTime = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Manila' })
const visitViews = { entries: ["Today's entries", 'No entries yet.'], inside: ['Visitors inside', 'No visitors inside.'],
  exits: ["Today's exits", 'No exits yet.'] } as const
type VisitView = keyof typeof visitViews

function readPassLink(text: string) {
  try {
    const link = new URL(text)
    const token = new URLSearchParams(link.hash.slice(1)).get('pass')
    if ((link.protocol === 'https:' || link.protocol === 'http:') && /^\/p\/?$/.test(link.pathname) && token && /^[A-Za-z0-9_-]{22}$/.test(token)) {
      return token
    }
  } catch { return undefined }
}

export function MainGate({ tenant }: { tenant: string }) {
  const path = '/associations/' + tenant + '/gate'
  const [entries, setEntries] = useState<EntryPage>()
  const [view, setView] = useState<VisitView>('entries')
  const [exit, setExit] = useState<{ passId: string; operationId: string }>()
  const [loading, setLoading] = useState(true)
  const [code, setCode] = useState('')
  const [scanner, setScanner] = useState(false)
  const [preview, setPreview] = useState<{ pass: GatePass; credential: string; operationId: string }>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')

  useEffect(() => {
    let active = true
    setLoading(true)
    void get<EntryPage>(path + '/' + view).then(value => { if (active) setEntries(value) })
      .catch(cause => { if (active) setError(describe(cause)) }).finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [path, view])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setMessage('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  function check(credential: string) {
    setPreview(undefined)
    void run(async () => {
      const pass = await post<GatePass>(path + '/validate', { credential })
      setPreview({ pass, credential, operationId: crypto.randomUUID() })
      setCode('')
    })
  }

  return <>
    <div className="office-heading"><h1>Main gate</h1><p>Scan a visitor’s QR or enter the six-digit code.</p></div>
    <form className="gate-check" onSubmit={event => { event.preventDefault(); setScanner(false); check(code) }}>
      <label className="field">Pass code<input value={code} disabled={busy} onChange={event => {
        setCode(event.target.value.replace(/[^0-9]/g, '').slice(0, 6)); setPreview(undefined); setError(''); setMessage('')
      }} className="gate-code" inputMode="numeric" autoComplete="off" pattern="[0-9]{6}" maxLength={6} required /></label>
      <div className="actions">
        <button type="button" className="secondary" disabled={busy} onClick={() => {
          setPreview(undefined); setError(''); setMessage(''); setScanner(!scanner)
        }}>Scan QR</button>
        <button type="submit" disabled={busy || code.length !== 6}>Check code</button>
      </div>
    </form>
    {scanner && <Suspense fallback={<p role="status">Loading QR scanner…</p>}><GateScanner onClose={() => setScanner(false)} onScan={text => {
      setScanner(false)
      const token = readPassLink(text)
      if (token) check(token)
      else setError('Scan a KomunidadPH visitor QR or enter the six-digit code.')
    }} /></Suspense>}
    {error && <p className="message error" role="alert">{error}</p>}
    {message && <p className="message" role="status">{message}</p>}
    {preview && <section className="review-panel gate-result" aria-label="Pass validation result">
      <h2>Valid pass</h2>
      <p>{preview.pass.visitorName} · Unit {preview.pass.unitCode}</p>
      <p>{phTime.formatRange(new Date(preview.pass.startsAt), new Date(preview.pass.endsAt))} PH · {preview.pass.entriesLeft} entry left</p>
      <button type="button" disabled={busy} onClick={() => void run(async () => {
        try { await post<Entry>(path + '/entries', { passId: preview.pass.passId, operationId: preview.operationId, credential: preview.credential }) }
        catch (cause) {
          if (cause instanceof ApiError && cause.code === 'gate.pass_unavailable') setPreview(undefined)
          throw cause
        }
        setPreview(undefined)
        setMessage('Entry logged.')
        setEntries(await get<EntryPage>(path + '/' + view))
      })}>Log entry</button>
    </section>}
    <div className="actions gate-views" role="group" aria-label="Gate activity views">
      {(Object.keys(visitViews) as VisitView[]).map(option => <button key={option} type="button" className="secondary"
        aria-pressed={view === option} disabled={busy} onClick={() => {
          if (option === view) return
          setView(option); setEntries(undefined); setExit(undefined); setCode(''); setError(''); setMessage('')
        }}>{visitViews[option][0]}</button>)}
    </div>
    <section className="review-panel gate-log" aria-label={visitViews[view][0]}>
      <h2>{visitViews[view][0]}</h2>
      {entries && view !== 'inside' && <p>Philippine date · {entries.date}</p>}
      <button type="button" className="secondary" disabled={busy || loading}
        onClick={() => void run(async () => setEntries(await get<EntryPage>(path + '/' + view)))}>Refresh {view === 'inside' ? 'visitors' : view}</button>
      {loading && <p role="status">Loading gate activity…</p>}
      {entries?.items.length === 0 && <p>{visitViews[view][1]}</p>}
      {entries && entries.items.length > 0 && <ul className="invites">{entries.items.map(entry => <li key={entry.passId}>
        <div><strong>{entry.visitorName}</strong><small>Unit {entry.unitCode}</small>
          <small>Entered <time dateTime={entry.enteredAt}>{phDateTime.format(new Date(entry.enteredAt))} PH</time></small>
          {entry.exitedAt && <small>Exited <time dateTime={entry.exitedAt}>{phDateTime.format(new Date(entry.exitedAt))} PH</time></small>}
        </div>
        {!entry.exitedAt && (exit?.passId === entry.passId ? <div className="actions">
          <button type="button" disabled={busy} onClick={() => void run(async () => {
            try { await post<Entry>(path + '/entries/' + entry.passId + '/exit', { operationId: exit.operationId }) }
            catch (cause) {
              if (cause instanceof ApiError && cause.code === 'gate.exit_unavailable') {
                setExit(undefined)
                setEntries(await get<EntryPage>(path + '/' + view))
              }
              throw cause
            }
            setExit(undefined)
            setMessage('Exit logged.')
            setEntries(await get<EntryPage>(path + '/' + view))
          })}>Confirm exit</button>
          <button type="button" className="secondary" disabled={busy} onClick={() => setExit(undefined)}>Cancel</button>
        </div> : <button type="button" className="secondary" disabled={busy} aria-label={'Log exit for ' + entry.visitorName}
          onClick={() => setExit({ passId: entry.passId, operationId: crypto.randomUUID() })}>Log exit</button>)}
      </li>)}</ul>}
      {entries?.nextCursor != null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
        const next = await get<EntryPage>(path + '/' + view + '?before=' + entries.nextCursor)
        if (next.date === entries.date || view === 'inside') setEntries({ ...next, items: [...entries.items, ...next.items] })
        else setEntries(await get<EntryPage>(path + '/' + view))
      })}>Load more visits</button>}
    </section>
  </>
}
