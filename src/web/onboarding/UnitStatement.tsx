import { useEffect, useRef, useState } from 'react'
import { describe, downloadAttachment, get, post } from './api'
import { formatCentavos } from './money'
import { OfficePaymentDialog } from './OfficePaymentDialog'
import { BankDeposits } from './BankDeposits'
import { BillingEmail } from './BillingEmail'
import { ChargeDisputeDialog } from './ChargeDisputeDialog'
import { OwnerPaymentPlan, PaymentPlanOffer } from './PaymentPlans'
import { PenaltyPreview } from './PenaltyPreview'
import { CheckoutReviewAction } from './CheckoutReview'

type Page<T> = { items: T[]; nextCursor: number | null }
export type StatementUnit = { id: string; code: string }
export type StatementShortcut = { unit: StatementUnit; uploadDeposit?: boolean }
type Unit = StatementUnit
type ReceivedStatement = { runId: string; unitId: string; unitCode: string; dueOn: string }
type Charge = { id: string; period: string | null; dueOn: string | null; entryOn: string; spaceCode: string | null;
  amountCentavos: number; balanceCentavos: number; originalChargeId: string | null; canReverse: boolean;
  paymentMethod: string | null; invoiceNumber: string | null; originalPaymentId: string | null; paymentReversed: boolean;
  canDispute: boolean; disputeStatus: 'Open' | 'Upheld' | 'Waived' | null; disputeDecisionReason: string | null;
  isDisputeWaiver: boolean; isPenalty: boolean }
type Statement = { unitId: string; unitCode: string; asOf: string; through: string; opening: { asOf: string; amountCentavos: number } | null;
  duesCentavos: number; penaltyCentavos: number; penaltyCreditCentavos: number; reversalCentavos: number;
  paymentCentavos: number; paymentReversalCentavos: number; balanceCentavos: number;
  canPostOfficePayments: boolean; canSubmitBankDeposit: boolean; canReadPaymentPlan: boolean; charges: Page<Charge>;
  leaseStartsOn?: string | null; leaseEndsOn?: string | null }
type Reversal = { effectiveOn: string }
const philippineYear = new Intl.DateTimeFormat('en-PH', { year: 'numeric', timeZone: 'Asia/Manila' })

export function StatementDirectory({ tenant, collections = false, canOfferPlan, shortcut }: {
  tenant: string; collections?: boolean; canOfferPlan: boolean; shortcut?: StatementShortcut
}) {
  const unitPath = '/associations/' + tenant + '/units'
  const [page, setPage] = useState<Page<Unit>>()
  const [selected, setSelected] = useState<Unit & { asOf?: string; uploadDeposit?: boolean } | undefined>(() =>
    shortcut ? { ...shortcut.unit, uploadDeposit: shortcut.uploadDeposit } : undefined)
  const [received, setReceived] = useState<ReceivedStatement[]>([])
  const [deliveryError, setDeliveryError] = useState('')
  const [search, setSearch] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [statementVersion, setStatementVersion] = useState(0)
  const path = unitPath + '/statements?search=' + encodeURIComponent(search)

  useEffect(() => {
    let mounted = true
    void get<Page<Unit>>(path).then(result => {
      if (mounted) {
        setPage(result)
        if (result.items.length === 1 && result.nextCursor == null) setSelected(current => current ?? result.items[0])
      }
    }).catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [path])

  useEffect(() => {
    if (collections) return
    let mounted = true
    void get<ReceivedStatement[]>(unitPath + '/statement-deliveries').then(items => { if (mounted) setReceived(items) })
      .catch(cause => { if (mounted) setDeliveryError(describe(cause)) })
    return () => { mounted = false }
  }, [collections, unitPath])

  return <>
    <div className="office-heading"><h1>{collections ? 'Collections' : 'Statement of account'}</h1>
      <p>{collections ? 'Review bank deposit slips and record cash or check received at the office.' : 'View opening balances, dues, and payments by unit.'}</p></div>
    {collections && <BankDeposits path={unitPath + '/bank-deposits'} review onPosted={() => setStatementVersion(value => value + 1)} />}
    {!collections && received.length > 0 && <section className="office-card review-panel">
      <h2>Delivered statements</h2>
      <ul className="invites">
        {received.map(item => <li key={item.runId + item.unitId}><div><strong>Unit {item.unitCode}</strong>
          <small>Due {item.dueOn}</small></div>
          <button type="button" className="secondary"
            aria-label={`Open delivered statement for ${item.unitCode} due ${item.dueOn}`}
            onClick={() => {
              setSelected({ id: item.unitId, code: item.unitCode, asOf: item.dueOn })
              setStatementVersion(value => value + 1)
            }}>Open statement</button></li>)}
      </ul>
    </section>}
    {!collections && deliveryError && <p className="message error" role="alert">{deliveryError}</p>}
    <div className="review-panels">
      <section className="office-card review-panel">
        <form className="opening-upload" onSubmit={event => {
          event.preventDefault()
          const value = String(new FormData(event.currentTarget).get('search')).trim()
          if (value === search) return
          setPage(undefined)
          setSelected(undefined)
          setError('')
          setSearch(value)
        }}>
          <label className="field">Search statement units<input name="search" type="search" maxLength={64} /></label>
          <button disabled={busy}>Search units</button>
        </form>
        {page && (page.items.length > 0 ? <div className="field statement-selector"><label htmlFor="statement-unit">Unit for statement</label>
          <select id="statement-unit" value={selected?.id ?? ''} disabled={busy}
            onChange={event => setSelected(page.items.find(unit => unit.id === event.target.value))}>
            <option value="" disabled>Select a unit</option>
            {selected && !page.items.some(unit => unit.id === selected.id) && <option value={selected.id}>{selected.code}</option>}
            {page.items.map(unit => <option key={unit.id} value={unit.id}>{unit.code}</option>)}
          </select>
        </div> : <p>{search ? 'No matching units.' : 'No units available for statements.'}</p>)}
        {!page && !error && <p role="status">Loading units…</p>}
        {page?.nextCursor != null && <button className="secondary" type="button" disabled={busy} onClick={async () => {
          setBusy(true)
          setError('')
          try {
            const next = await get<Page<Unit>>(path + '&after=' + page.nextCursor)
            setPage({ ...next, items: [...page.items, ...next.items] })
          } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
        }}>Load more statement units</button>}
        {error && <p className="message error" role="alert">{error}</p>}
      </section>
      {selected && <section className="office-card review-panel">
        <UnitStatement key={selected.id + '-' + (selected.asOf ?? '') + '-' + statementVersion}
          unitPath={unitPath + '/' + selected.id} initialAsOf={selected.asOf} canOfferPlan={canOfferPlan}
          initialDepositUpload={selected.uploadDeposit} />
      </section>}
    </div>
  </>
}

export function UnitStatement({ unitPath, collapsed, initialAsOf, canOfferPlan, initialDepositUpload }: {
  unitPath: string; collapsed?: boolean; initialAsOf?: string; canOfferPlan: boolean; initialDepositUpload?: boolean
}) {
  const [opened, setOpened] = useState(false)
  if (!collapsed) return <StatementDetails unitPath={unitPath} initialAsOf={initialAsOf} canOfferPlan={canOfferPlan}
    initialDepositUpload={initialDepositUpload} />
  return <details className="unit-billing" onToggle={event => { if (event.currentTarget.open) setOpened(true) }}>
    <summary>Unit ledger and statement</summary>
    {opened && <StatementDetails unitPath={unitPath} canOfferPlan={canOfferPlan} />}
  </details>
}

function StatementDetails({ unitPath, initialAsOf, canOfferPlan, initialDepositUpload }: {
  unitPath: string; initialAsOf?: string; canOfferPlan: boolean; initialDepositUpload?: boolean
}) {
  const path = unitPath + '/statement'
  const [statement, setStatement] = useState<Statement>()
  const [selectedCharge, setSelectedCharge] = useState<Charge>()
  const [disputedCharge, setDisputedCharge] = useState<Charge>()
  const [recordingPayment, setRecordingPayment] = useState(false)
  const [offeringPlan, setOfferingPlan] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')
  const reversalDialog = useRef<HTMLDialogElement>(null)

  useEffect(() => {
    let mounted = true
    const query = initialAsOf ? '?asOf=' + encodeURIComponent(initialAsOf) : ''
    void get<Statement>(path + query).then(result => { if (mounted) setStatement(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [path, initialAsOf])

  useEffect(() => {
    const dialog = reversalDialog.current
    dialog?.showModal()
    return () => dialog?.close()
  }, [selectedCharge])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setStatus('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  return <>
    {!statement && !error && <p role="status">Loading statement…</p>}
    {statement && <>
      <div className="unit-drawer-head">
        <h2>Unit {statement.unitCode}</h2>
        {(statement.canPostOfficePayments || canOfferPlan) && <div className="actions">
          {statement.canPostOfficePayments && <button type="button" disabled={busy} onClick={() => {
            setSelectedCharge(undefined)
            setRecordingPayment(true)
          }}>Record cash or check</button>}
          {canOfferPlan && <button type="button" className="secondary" disabled={busy}
            onClick={() => setOfferingPlan(true)}>Offer payment plan</button>}
        </div>}
      </div>
      {offeringPlan && <PaymentPlanOffer unitsPath={unitPath.slice(0, unitPath.lastIndexOf('/'))}
        initialUnit={{ id: statement.unitId, code: statement.unitCode }} onClose={() => setOfferingPlan(false)} onOffered={() => {
          setOfferingPlan(false)
          setStatus('Plan offered to the owner.')
        }} />}
      {statement.leaseStartsOn && <p>This statement covers entries from {statement.leaseStartsOn} up to the lease end on {statement.leaseEndsOn}.</p>}
      {statement.canReadPaymentPlan && <OwnerPaymentPlan unitPath={unitPath} />}
      {recordingPayment && <OfficePaymentDialog unitPath={unitPath} unitCode={statement.unitCode}
        onClose={() => setRecordingPayment(false)} onPosted={receipt => {
          setRecordingPayment(false)
          void run(async () => {
            setStatus(`Payment posted for ${receipt.receivedOn}.`)
            setStatement(await get<Statement>(path + '?asOf=' + encodeURIComponent(statement.asOf)))
          })
        }} />}
      <form className="opening-upload" key={statement.asOf} onSubmit={event => {
        event.preventDefault()
        const date = String(new FormData(event.currentTarget).get('asOf'))
        void run(async () => {
          setSelectedCharge(undefined)
          setStatement(await get<Statement>(path + '?asOf=' + encodeURIComponent(date)))
        })
      }}>
        <label className="field">Statement as of<input name="asOf" type="date" min={statement.leaseStartsOn ?? undefined}
          required defaultValue={statement.asOf} disabled={busy} /></label>
        <button disabled={busy}>View statement</button>
      </form>
      <dl className="statement-summary">
        {!statement.leaseStartsOn && <div><dt>Opening balance</dt><dd>{statement.opening ? formatCentavos(statement.opening.amountCentavos) : 'Unavailable'}
          {statement.opening && <small>Dated {statement.opening.asOf}</small>}</dd></div>}
        <div><dt>Posted dues</dt><dd>{formatCentavos(statement.duesCentavos)}</dd></div>
        {statement.penaltyCentavos > 0 && <div><dt>Posted penalties</dt><dd>{formatCentavos(statement.penaltyCentavos)}</dd></div>}
        {statement.penaltyCreditCentavos < 0 && <div><dt>Penalty credits</dt><dd>{formatCentavos(statement.penaltyCreditCentavos)}</dd></div>}
        {statement.reversalCentavos !== 0 && <div><dt>Reversals</dt><dd>{formatCentavos(statement.reversalCentavos)}</dd></div>}
        {statement.paymentCentavos !== 0 && <div><dt>Payments</dt><dd>{formatCentavos(statement.paymentCentavos)}</dd></div>}
        {statement.paymentReversalCentavos > 0 && <div><dt>Payment reversals</dt><dd>{formatCentavos(statement.paymentReversalCentavos)}</dd></div>}
        <div><dt>{statement.leaseStartsOn ? 'Lease balance' : 'Balance'} as of {statement.asOf}</dt><dd>{formatCentavos(statement.balanceCentavos)}</dd></div>
      </dl>
      {statement.canSubmitBankDeposit && statement.balanceCentavos > 0 && <CheckoutReviewAction unitPath={unitPath} />}
      <PenaltyPreview unitPath={unitPath} statementThrough={statement.through} />
      {statement.charges.items.length > 0 ? <div className="audit-table-wrap" role="region" aria-label="Statement entries" tabIndex={0}>
        <table className="statement-table">
          <thead><tr><th scope="col">Date</th><th scope="col">Description</th><th scope="col">Amount</th><th scope="col">Balance</th></tr></thead>
          <tbody>{statement.charges.items.map(charge => <tr key={(charge.originalPaymentId ? 'payment-reversal' :
            charge.paymentMethod ?? (charge.originalChargeId ? 'reversal' : 'charge')) + charge.id}>
            <td><time dateTime={charge.entryOn}>{charge.entryOn}</time></td>
            <td>{charge.paymentMethod ? `${charge.originalPaymentId ? 'Payment reversal' : 'Payment'} · ${charge.paymentMethod}`
              : charge.isPenalty ? `${charge.originalChargeId ? (charge.isDisputeWaiver ? 'Penalty waiver' : 'Penalty correction') : 'Late penalty'} · ${charge.spaceCode ?? 'Unit dues'}`
              : charge.originalChargeId ? `${charge.isDisputeWaiver ? 'Waiver' : 'Reversal'} · ${charge.spaceCode ?? 'Unit dues'}`
              : charge.spaceCode ? `Dues · ${charge.spaceCode}` : 'Unit dues'}
              {(charge.originalChargeId || charge.isPenalty) && <small>Original due date {charge.dueOn}</small>}
              {charge.invoiceNumber && <small>Invoice {charge.invoiceNumber}</small>}
              {charge.paymentReversed && <small>Reversed</small>}
              {charge.disputeStatus && <small>{charge.disputeStatus === 'Open' ? 'Dispute open' : `Charge ${charge.disputeStatus.toLowerCase()}`}</small>}
              {charge.disputeDecisionReason && <small className="dispute-reason">{charge.disputeDecisionReason}</small>}
              {charge.canDispute && <div><button type="button" className="secondary statement-reverse" disabled={busy}
                aria-label={charge.isPenalty ? `Dispute penalty for ${charge.spaceCode ?? 'unit dues'} assessed ${charge.entryOn}`
                  : `Dispute ${charge.spaceCode ?? 'unit dues'} due ${charge.dueOn}`}
                onClick={() => setDisputedCharge(charge)}>Dispute</button></div>}
              {charge.canReverse && <div><button type="button" className="secondary statement-reverse" disabled={busy}
                aria-label={charge.paymentMethod ? `Reverse ${charge.paymentMethod.toLowerCase()} payment on ${charge.entryOn}`
                  : charge.isPenalty ? `Correct penalty for ${charge.spaceCode ?? 'unit dues'} assessed ${charge.entryOn}`
                  : `Reverse ${charge.spaceCode ?? 'unit dues'} due ${charge.dueOn}`}
                onClick={() => setSelectedCharge(charge)}>{charge.isPenalty ? 'Correct' : 'Reverse'}</button></div>}
            </td>
            <td>{formatCentavos(charge.amountCentavos)}</td><td>{formatCentavos(charge.balanceCentavos)}</td>
          </tr>)}</tbody>
        </table>
      </div> : <p>No entries posted through this date.</p>}
      {selectedCharge && <dialog ref={reversalDialog} className="payment-dialog"
        aria-label={selectedCharge.isPenalty ? 'Correct this penalty' : selectedCharge.paymentMethod ? 'Reverse this payment' : 'Reverse this charge'}
        onCancel={event => { event.preventDefault(); if (!busy) setSelectedCharge(undefined) }}>
      <form key={selectedCharge.id} onSubmit={event => {
        event.preventDefault()
        if (busy) return
        const reason = new FormData(event.currentTarget).get('reason')
        const payment = selectedCharge.paymentMethod
        const reversePath = payment ? unitPath + '/payments/' : path + '/charges/'
        void run(async () => {
          const reversal = await post<Reversal>(reversePath + selectedCharge.id + '/reverse', { reason })
          setSelectedCharge(undefined)
          setStatus(`${selectedCharge.isPenalty ? 'Penalty credit' : payment ? 'Payment reversal' : 'Reversal'} posted effective ${reversal.effectiveOn}.`)
          setStatement(await get<Statement>(path + '?asOf=' + encodeURIComponent(statement.asOf)))
        })
      }}>
        <h2>{selectedCharge.isPenalty ? 'Correct this penalty' : selectedCharge.paymentMethod ? 'Reverse this payment' : 'Reverse this charge'}</h2>
        <p>{selectedCharge.paymentMethod ?? selectedCharge.spaceCode ?? 'Unit dues'} · {formatCentavos(Math.abs(selectedCharge.amountCentavos))}</p>
        {selectedCharge.paymentMethod && <p>The statement will keep the original payment and add a reversal entry.</p>}
        {selectedCharge.isPenalty && <p>A credit for the full penalty amount will appear on the statement.</p>}
        <label className="field">{selectedCharge.isPenalty ? 'Reason for correction' : 'Reason for reversal'}
          <input name="reason" maxLength={240} required autoFocus disabled={busy} /></label>
        {error && <p className="message error" role="alert">{error}</p>}
        <div className="actions">
          <button type="button" className="secondary" disabled={busy} onClick={() => setSelectedCharge(undefined)}>Cancel</button>
          <button disabled={busy}>{selectedCharge.isPenalty ? 'Post penalty credit' : selectedCharge.paymentMethod ? 'Reverse payment' : 'Post reversal'}</button>
        </div>
      </form></dialog>}
      {disputedCharge && <ChargeDisputeDialog path={path + '/charges/' + disputedCharge.id + '/dispute'}
        summary={`${disputedCharge.isPenalty ? 'Late penalty · ' : ''}${disputedCharge.spaceCode ?? 'Unit dues'} · ${formatCentavos(disputedCharge.amountCentavos)}`}
        onClose={() => setDisputedCharge(undefined)} onSaved={() => {
          setDisputedCharge(undefined)
          void run(async () => {
            setStatement(await get<Statement>(path + '?asOf=' + encodeURIComponent(statement.asOf)))
            setStatus('Dispute sent to the board.')
          })
        }} />}
      {statement.charges.nextCursor != null && <button type="button" className="secondary review-refresh" disabled={busy}
        onClick={() => void run(async () => {
          const query = new URLSearchParams({ asOf: statement.asOf, through: statement.through, after: String(statement.charges.nextCursor) })
          const next = await get<Statement>(path + '?' + query)
          setStatement({ ...next, charges: { ...next.charges, items: [...statement.charges.items, ...next.charges.items] } })
        })}>Load more charges</button>}
      {statement.canSubmitBankDeposit && <YearEndDownload statement={statement} path={path + '/year-end.csv'} />}
      {statement.canSubmitBankDeposit && <BankDeposits path={unitPath + '/bank-deposits'} initialUpload={initialDepositUpload} />}
      {statement.canSubmitBankDeposit && <BillingEmail path={unitPath.slice(0, unitPath.lastIndexOf('/')) + '/billing-contact'} />}
    </>}
    {error && !selectedCharge && <p className="message error" role="alert">{error}</p>}
    {status && <p className="message" role="status">{status}</p>}
  </>
}

function YearEndDownload({ statement, path }: { statement: Statement; path: string }) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const latestYear = Number(philippineYear.format(new Date(statement.through)))
  const earliestYear = Math.max(2000, Number(statement.leaseStartsOn?.slice(0, 4) ?? 2000))
  const yearShown = Math.min(latestYear, Math.max(earliestYear, Number(statement.asOf.slice(0, 4))))

  return <section className="year-end-summary" aria-label="Year-end summary">
    <h3>Year-end summary</h3>
    <p>The current year covers activity posted through today.{statement.leaseStartsOn ? ' Your summary covers your lease period.' : ''}</p>
    <form className="opening-upload" onSubmit={event => {
      event.preventDefault()
      const year = Number(new FormData(event.currentTarget).get('year'))
      setBusy(true)
      setError('')
      void downloadAttachment(path + '?year=' + year)
        .catch(cause => setError(describe(cause)))
        .finally(() => setBusy(false))
    }}>
      <label className="field">Summary year<input key={yearShown} type="number" name="year" min={earliestYear} max={latestYear}
        step="1" defaultValue={yearShown} required disabled={busy} /></label>
      <button type="submit" className="secondary" disabled={busy}>Download year-end summary (CSV)</button>
    </form>
    {error && <p className="message error" role="alert">{error}</p>}
  </section>
}
