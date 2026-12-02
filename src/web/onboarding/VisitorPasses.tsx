import { useEffect, useRef, useState } from 'react'
import QRCode from 'qrcode'
import { describe, get, post } from './api'

type Pass = { id: string; unitId: string; unitCode: string; visitorName: string; startsAt: string;
  endsAt: string; revokedAt: string | null; code: string | null; enteredAt: string | null; exitedAt: string | null }
type PassPage = { units: { id: string; code: string }[]; items: Pass[]; nextCursor: number | null }
const formatVisit = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Manila' })
const linkFor = (token: string) => new URL('/p/#pass=' + token, window.location.origin).href

function PassQr({ token }: { token: string }) {
  const canvas = useRef<HTMLCanvasElement>(null)
  const [ready, setReady] = useState(false)
  const [error, setError] = useState(false)
  const link = linkFor(token)

  useEffect(() => {
    let active = true
    if (canvas.current) {
      void QRCode.toCanvas(canvas.current, link, { scale: 5, margin: 4, errorCorrectionLevel: 'M' })
        .then(() => { if (active) setReady(true) }).catch(() => { if (active) setError(true) })
    }
    return () => { active = false }
  }, [link])

  return <div className="visitor-pass-qr">
    <canvas ref={canvas} role="img" aria-label="Visitor pass QR code" hidden={!ready} />
    {error && <p role="alert">The QR image could not be generated. Share the pass link or use the fallback code.</p>}
    <label className="field">Pass link<input value={link} readOnly onFocus={event => event.currentTarget.select()} /></label>
    {ready && <button type="button" className="secondary" onClick={() => {
      canvas.current?.toBlob(blob => {
        if (!blob) { setError(true); return }
        const url = URL.createObjectURL(blob)
        const download = document.createElement('a')
        download.href = url
        download.download = 'komunidad-visitor-pass.png'
        document.body.append(download)
        download.click()
        download.remove()
        setTimeout(() => URL.revokeObjectURL(url), 1000)
      })
    }}>Download QR code</button>}
  </div>
}

export function PublicVisitorPass() {
  const token = new URLSearchParams(location.hash.slice(1)).get('pass')
  return <>
    <h1>Visitor pass</h1>
    {token && /^[A-Za-z0-9_-]{22}$/.test(token) ? <>
      <p>Show this QR code at the gate during the visit window your host shared.</p>
      <PassQr token={token} />
    </> : <p>Ask your host for the original pass link.</p>}
  </>
}

export function VisitorPasses({ tenant }: { tenant: string }) {
  const path = '/associations/' + tenant + '/visitor-passes'
  const [page, setPage] = useState<PassPage>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const [draft, setDraft] = useState<string>()
  const [revoking, setRevoking] = useState<string>()
  const [issued, setIssued] = useState<{ id: string; token: string }>()
  const today = new Date(Date.now() + 8 * 3600000).toISOString().slice(0, 10)

  useEffect(() => {
    let active = true
    void get<PassPage>(path).then(data => { if (active) setPage(data) }).catch(cause => { if (active) setError(describe(cause)) })
    return () => { active = false }
  }, [path])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setMessage('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  return <>
    <div className="office-heading"><h1>Visitor passes</h1><p>Create a one-entry pass for a visitor to your unit.</p></div>
    <div className="actions compliance-actions">
      {!!page?.units.length && !draft && <button type="button" disabled={busy} onClick={() => setDraft(crypto.randomUUID())}>New visitor pass</button>}
      <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
        const updated = await get<PassPage>(path)
        if (updated.items.some(pass => pass.id === issued?.id && !pass.code)) setIssued(undefined)
        setPage(updated)
      })}>Refresh passes</button>
    </div>
    {error && <p role="alert" className="message error">{error}</p>}
    {message && <p role="status" className="message">{message}</p>}
    {!page && !error && <p role="status">Loading visitor passes…</p>}
    {page?.units.length === 0 && <p>An eligible unit assignment is required to create a visitor pass.</p>}
    {draft && !!page?.units.length && <form className="privacy-request-form" onSubmit={event => {
      event.preventDefault()
      const values = new FormData(event.currentTarget)
      const day = String(values.get('day'))
      const startTime = String(values.get('starts'))
      const endTime = String(values.get('ends'))
      const starts = new Date(day + 'T' + startTime + ':00+08:00')
      const ends = endTime === '00:00' ? new Date(Date.parse(day + 'T00:00:00+08:00') + 86400000)
        : new Date(day + 'T' + endTime + ':00+08:00')
      void run(async () => {
        const result = await post<{ token: string | null }>(path, { id: draft, unitId: values.get('unit'), visitorName: values.get('visitor'),
          startsAt: starts.toISOString(), endsAt: ends.toISOString() })
        setIssued(result.token ? { id: draft, token: result.token } : undefined)
        setDraft(undefined)
        setMessage(result.token ? 'Visitor pass created.' : 'This pass was already created. Its fallback code is in your history.')
        setPage(await get<PassPage>(path))
      })
    }}>
      <label className="field">Host unit<select name="unit" required>{page.units.map(unit => <option key={unit.id} value={unit.id}>{unit.code}</option>)}</select></label>
      <label className="field">Visitor name<input name="visitor" maxLength={100} required /></label>
      <div className="grid">
        <label className="field">Visit date (PH)<input name="day" type="date" min={today} defaultValue={today} required /></label>
        <label className="field">From (PH)<input name="starts" type="time" required /></label>
        <label className="field">Until (PH)<input name="ends" type="time" aria-describedby="visit-midnight" required /></label>
      </div>
      <p id="visit-midnight">Choose 12:00 AM for a window that ends at midnight.</p>
      <div className="actions"><button type="submit" disabled={busy}>Create pass</button>
        <button type="button" className="secondary" disabled={busy} onClick={() => setDraft(undefined)}>Cancel</button></div>
    </form>}
    {issued && <section className="review-panel" aria-label="New visitor pass QR">
      <h2>Share this pass</h2><p>Save the QR or copy the link before leaving this screen. Your history keeps the six-digit fallback.</p>
      <PassQr key={issued.id} token={issued.token} />
    </section>}
    {page && <section className="review-panel" aria-label="My visitor pass history">
      <h2>My passes</h2>
      {page.items.length === 0 && <p>No visitor passes yet.</p>}
      {page.items.map(pass => {
        const state = pass.exitedAt ? 'Exited' : pass.enteredAt ? 'Used at the gate' : pass.revokedAt ? 'Revoked' : Date.parse(pass.endsAt) <= Date.now() ? 'Expired'
          : Date.parse(pass.startsAt) > Date.now() ? 'Scheduled' : 'Active'
        return <article key={pass.id} className="announcement-item">
          <header><h3>{pass.visitorName}</h3><small>{state}</small></header>
          <p>Unit {pass.unitCode} · {formatVisit.formatRange(new Date(pass.startsAt), new Date(pass.endsAt))} PH</p>
          {pass.exitedAt && <p>Left at {formatVisit.format(new Date(pass.exitedAt))} PH</p>}
          {pass.code && state !== 'Expired' && <p>Fallback code <strong className="visitor-pass-code">{pass.code}</strong></p>}
          {(state === 'Active' || state === 'Scheduled') && (revoking === pass.id ? <div className="actions">
            <button type="button" disabled={busy} onClick={() => void run(async () => {
              await post(path + '/' + pass.id + '/revoke', {})
              if (issued?.id === pass.id) setIssued(undefined)
              setRevoking(undefined)
              setPage(await get<PassPage>(path))
              setMessage('Visitor pass revoked.')
            })}>Confirm revocation</button>
            <button type="button" className="secondary" disabled={busy} onClick={() => setRevoking(undefined)}>Cancel</button>
          </div> : <button type="button" className="secondary" disabled={busy} aria-label={'Revoke pass for ' + pass.visitorName}
            onClick={() => setRevoking(pass.id)}>Revoke pass</button>)}
        </article>
      })}
      {page.nextCursor != null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
        const next = await get<PassPage>(path + '?before=' + page.nextCursor)
        setPage({ ...next, items: [...page.items, ...next.items] })
      })}>Load earlier passes</button>}
    </section>}
  </>
}
