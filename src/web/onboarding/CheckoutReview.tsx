import { useEffect, useRef, useState } from 'react'
import { describe, get, post } from './api'
import { formatCentavos, parseCentavos } from './money'

type MethodQuote = { method: string; feeCentavos: number; totalCentavos: number }
type Quote = { association: string; unitCode: string; asOf: string; balanceCentavos: number; amountCentavos: number;
  methods: MethodQuote[]; feeScheduleVersion?: string | null; sandboxAvailable?: boolean }
type SandboxAcknowledgment = { reference: string; amountCentavos: number; feeCentavos: number; recordedAt: string }
export type SandboxCheckout = {
  id: string; status: 'Opening' | 'Ready' | 'Unconfirmed' | 'Verified'; checkoutUrl?: string
  acknowledgment?: SandboxAcknowledgment
}
export function sandboxStatus(status: SandboxCheckout['status']) {
  switch (status) {
    case 'Opening': return 'PayMongo is preparing your test checkout.'
    case 'Ready': return 'Test checkout is ready. Payment verification is pending.'
    case 'Unconfirmed': return 'PayMongo could not confirm that this test checkout opened.'
    case 'Verified': return 'PayMongo confirmed this sandbox payment.'
  }
}

export function SandboxPaymentAcknowledgment({ acknowledgment }: { acknowledgment: SandboxAcknowledgment }) {
  return <div className="sandbox-acknowledgment">
    <h3>Sandbox payment acknowledgment</h3>
    <dl className="statement-summary">
      <div><dt>Test dues payment</dt><dd>{formatCentavos(acknowledgment.amountCentavos)}</dd></div>
      <div><dt>Convenience fee</dt><dd>{formatCentavos(acknowledgment.feeCentavos)}</dd></div>
      <div><dt>Total verified</dt><dd>{formatCentavos(acknowledgment.amountCentavos + acknowledgment.feeCentavos)}</dd></div>
      <div><dt>Recorded in Philippine time</dt><dd><time dateTime={acknowledgment.recordedAt}>
        {new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Manila' })
          .format(new Date(acknowledgment.recordedAt))}
      </time></dd></div>
    </dl>
    <p className="sandbox-reference">Reference {acknowledgment.reference}</p>
    <p>This payment was recorded in the sandbox ledger only. Your statement balance stays the same.</p>
  </div>
}
const methodNames: Record<string, string> = { qrph: 'QR Ph', gcash: 'GCash', paymaya: 'Maya', card: 'Debit or credit card' }
const amountInput = (centavos: number) => Math.floor(centavos / 100) + '.' + String(centavos % 100).padStart(2, '0')

export function CheckoutReviewAction({ unitPath }: { unitPath: string }) {
  const [open, setOpen] = useState(false)
  return <>
    <button type="button" className="secondary" onClick={() => setOpen(true)}>Review online payment</button>
    {open && <CheckoutDialog path={unitPath + '/checkout'} close={() => setOpen(false)} />}
  </>
}

function CheckoutDialog({ path, close }: { path: string; close: () => void }) {
  const dialog = useRef<HTMLDialogElement>(null)
  const [quote, setQuote] = useState<Quote>()
  const [amount, setAmount] = useState('')
  const [method, setMethod] = useState('')
  const [review, setReview] = useState(false)
  const [busy, setBusy] = useState(true)
  const [error, setError] = useState('')
  const [starting, setStarting] = useState(false)
  const attempt = useRef<string>(undefined)
  const [checkout, setCheckout] = useState<SandboxCheckout>()
  const selected = quote?.methods.find(option => option.method === method)

  useEffect(() => {
    dialog.current?.showModal()
    let mounted = true
    void get<Quote>(path + '/review').then(result => {
      if (!mounted) return
      setQuote(result)
      setAmount(amountInput(result.amountCentavos))
    }).catch(cause => { if (mounted) setError(describe(cause)) })
      .finally(() => { if (mounted) setBusy(false) })
    return () => { mounted = false }
  }, [path])

  async function updateAmount() {
    setBusy(true)
    setError('')
    setMethod('')
    setReview(false)
    try {
      const next = await get<Quote>(path + '/review?amountCentavos=' + parseCentavos(amount))
      setQuote(next)
      setAmount(amountInput(next.amountCentavos))
    } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  async function openSandbox() {
    if (!quote || !selected || starting) return
    const id = attempt.current ??= crypto.randomUUID()
    setStarting(true)
    setError('')
    try {
      setCheckout(checkout ? await get<SandboxCheckout>(path + '/sandbox/' + id) :
        await post<SandboxCheckout>(path + '/sandbox', {
          id, method: selected.method, amountCentavos: quote.amountCentavos, feeCentavos: selected.feeCentavos,
          feeScheduleVersion: quote.feeScheduleVersion ?? null,
        }))
    } catch (cause) { setError(describe(cause)) } finally { setStarting(false) }
  }

  return <dialog ref={dialog} className="payment-dialog checkout-review" aria-labelledby="checkout-review-title" onClose={close}
    onCancel={event => { if (starting) event.preventDefault() }}>
    <h2 id="checkout-review-title">{review ? 'Review payment and fee' : 'Review online payment'}</h2>
    {busy && <p role="status">Loading payment options…</p>}
    {error && <p className="message error" role="alert">{error}</p>}
    {quote && <>
      <p>{quote.association} · Unit {quote.unitCode}</p>
      <p>Amount due as of {quote.asOf} <strong>{formatCentavos(quote.balanceCentavos)}</strong></p>
      {quote.balanceCentavos === 0 ? <p>No outstanding balance.</p> : review && selected ? <>
        <dl className="statement-summary">
          <div><dt>Payment method</dt><dd>{methodNames[selected.method]}</dd></div>
          <div><dt>Amount toward dues</dt><dd>{formatCentavos(quote.amountCentavos)}</dd></div>
          <div><dt>Convenience fee</dt><dd>{formatCentavos(selected.feeCentavos)}</dd></div>
          <div><dt>Total</dt><dd>{formatCentavos(selected.totalCentavos)}</dd></div>
        </dl>
        {quote.sandboxAvailable && selected.method === 'qrph' ? <>
          <p><strong>PayMongo sandbox.</strong> Use PayMongo’s test controls. Scanning with a bank or wallet app can move real money.</p>
          {checkout && <p role="status">{sandboxStatus(checkout.status)}</p>}
          {checkout?.acknowledgment ? <SandboxPaymentAcknowledgment acknowledgment={checkout.acknowledgment} /> :
            selected.totalCentavos < 100 ? <p>QR Ph requires a total of at least ₱1.00.</p> :
            checkout?.checkoutUrl ? <a className="checkout-handoff" href={checkout.checkoutUrl}
              referrerPolicy="no-referrer">Continue to PayMongo sandbox</a> :
            checkout?.status !== 'Unconfirmed' && <button type="button" disabled={starting} onClick={() => void openSandbox()}>
              {starting ? 'Checking test checkout…' : checkout ? 'Refresh checkout status' : 'Accept and open test checkout'}
            </button>}
        </> : <p>Hosted payment is pending setup.</p>}
      </> : <>
        <form className="opening-upload" onSubmit={event => { event.preventDefault(); void updateAmount() }}>
          <label className="field">Payment amount (PHP)<input inputMode="decimal" value={amount} maxLength={17}
            onChange={event => { setAmount(event.target.value); setMethod('') }} pattern="[0-9]+([.][0-9]{1,2})?" required disabled={busy} /></label>
          <button type="submit" className="secondary" disabled={busy}>Update amount</button>
        </form>
        {quote.methods.length === 0 ? <p>No online payment methods are available for this amount.</p> :
          <fieldset className="checkout-methods" disabled={busy || parseCentavos(amount) !== quote.amountCentavos}>
            <legend>Payment method</legend>
            {quote.methods.map(option => <label key={option.method} className="dashboard-row">
              <span><input type="radio" name="checkout-method" value={option.method} checked={method === option.method}
                onChange={() => setMethod(option.method)} /> {methodNames[option.method]}</span>
              <span>{option.feeCentavos ? formatCentavos(option.feeCentavos) + ' fee' : 'No convenience fee'}</span>
            </label>)}
          </fieldset>}
      </>}
      <p>Cash, check, and verified bank deposit are available without a convenience fee.</p>
    </>}
    <div className="actions">
      <button type="button" className="secondary" disabled={starting} onClick={() => dialog.current?.close()}>Close</button>
      {review ? <button type="button" className="secondary" disabled={starting || !!attempt.current}
        onClick={() => setReview(false)}>Back to payment methods</button>
        : selected && <button type="button" disabled={busy} onClick={() => setReview(true)}>Review payment and fee</button>}
    </div>
  </dialog>
}
