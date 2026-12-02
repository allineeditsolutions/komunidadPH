import { useEffect, useId, useRef, useState } from 'react'
import { describe, post } from './api'
import { parseCentavos } from './money'

type Receipt = { receivedOn: string }

export function OfficePaymentDialog({ unitPath, unitCode, developerDues = false, onClose, onPosted }: {
  unitPath: string; unitCode: string; developerDues?: boolean; onClose: () => void; onPosted: (receipt: Receipt) => void
}) {
  const dialog = useRef<HTMLDialogElement>(null)
  const heading = useId()
  const [requestId] = useState(() => crypto.randomUUID())
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    const element = dialog.current
    element?.showModal()
    return () => element?.close()
  }, [])

  return <dialog ref={dialog} className="payment-dialog" aria-labelledby={heading}
    onCancel={event => { event.preventDefault(); if (!busy) onClose() }}>
    <h2 id={heading}>{developerDues ? 'Record developer payment' : 'Record cash or check payment'}</h2>
    <form onSubmit={async event => {
      event.preventDefault()
      if (busy) return
      const data = new FormData(event.currentTarget)
      const amountCentavos = parseCentavos(String(data.get('amount')))
      if (!Number.isSafeInteger(amountCentavos) || amountCentavos < 1 || amountCentavos > 9_000_000_000_000) {
        setError('Enter an amount above zero in pesos with up to two decimal places.')
        return
      }
      setError('')
      setBusy(true)
      try {
        const receipt = await post<Receipt>(unitPath + '/payments', {
          requestId, amountCentavos, method: data.get('method'), invoiceNumber: data.get('invoiceNumber'),
        })
        onPosted(receipt)
      } catch (cause) {
        setError(describe(cause))
      } finally {
        setBusy(false)
      }
    }}>
      <p>Unit {unitCode}</p>
      {developerDues && <p>Applies to the oldest outstanding developer charges for this unit.</p>}
      <label className="field">Amount (PHP)<input name="amount" inputMode="decimal" pattern="[0-9]+([.][0-9]{1,2})?"
        required autoFocus disabled={busy} /></label>
      <label className="field">Method<select name="method" disabled={busy}>
        <option value="Cash">Cash at office</option>
        <option value="Check">Check</option>
      </select></label>
      <label className="field">Association BIR invoice number (optional)<input name="invoiceNumber" maxLength={80}
        disabled={busy} /></label>
      {error && <p className="message error" role="alert">{error}</p>}
      <div className="actions">
        <button className="secondary" type="button" onClick={onClose} disabled={busy}>Cancel</button>
        <button disabled={busy}>Post payment</button>
      </div>
    </form>
  </dialog>
}
