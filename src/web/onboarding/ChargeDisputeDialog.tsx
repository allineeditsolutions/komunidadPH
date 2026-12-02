import { useEffect, useRef, useState } from 'react'
import { describe, post } from './api'

export function ChargeDisputeDialog({ path, summary, waived, onClose, onSaved }: {
  path: string; summary: string; waived?: boolean; onClose: () => void; onSaved: () => void
}) {
  const dialog = useRef<HTMLDialogElement>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const title = waived === undefined ? 'Dispute a charge' : waived ? 'Waive charge' : 'Uphold charge'
  useEffect(() => {
    const element = dialog.current
    element?.showModal()
    return () => element?.close()
  }, [])

  return <dialog ref={dialog} className="payment-dialog" aria-label={title}
    onCancel={event => { event.preventDefault(); if (!busy) onClose() }}>
    <form onSubmit={async event => {
      event.preventDefault()
      if (busy) return
      const reason = new FormData(event.currentTarget).get('reason')
      setBusy(true)
      setError('')
      try {
        await post(path, waived === undefined ? { reason } : { waived, reason })
        onSaved()
      } catch (cause) {
        setError(describe(cause))
        setBusy(false)
      }
    }}>
      <h2>{title}</h2>
      <p>{summary}</p>
      {waived === true && <p>The waiver adds an offsetting entry to the statement.</p>}
      <label className="field">{waived === undefined ? 'What should the board know?' : 'Decision reason'}
        <textarea name="reason" rows={4} maxLength={240} required autoFocus disabled={busy} />
      </label>
      {error && <p className="message error" role="alert">{error}</p>}
      <div className="actions">
        <button type="button" className="secondary" onClick={onClose} disabled={busy}>Cancel</button>
        <button disabled={busy}>{waived === undefined ? 'Send to the board' : 'Record decision'}</button>
      </div>
    </form>
  </dialog>
}
