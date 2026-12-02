import { useEffect, useRef, useState } from 'react'
import { ApiError, describe, get, post } from './api'
import { formatCentavos } from './money'

type Unit = { id: string; code: string }
type Page<T> = { items: T[]; nextCursor: number | null }
type Terms = { unitCode: string; totalCentavos: number; firstDueOn: string; ownerGrantId: string }
type Installment = { dueOn: string; amountCentavos: number; coveredCentavos?: number }
type Progress = { paidCentavos: number; adjustedCentavos: number; remainingCentavos: number; overdueCentavos: number;
  coveredInstallments: number; installments: Installment[] }
type Plan = { id: string; unitId: string; unitCode: string; totalCentavos: number; months: number; firstDueOn: string;
  status: 'Awaiting owner acceptance' | 'Current' | 'Behind' | 'Completed' | 'Withdrawn' | 'Expired';
  acceptedAt: string | null; progress?: Progress | null }

function installments({ totalCentavos, firstDueOn, months }: Pick<Plan, 'totalCentavos' | 'firstDueOn' | 'months'>): Installment[] {
  const first = new Date(firstDueOn + 'T00:00:00Z')
  const remainder = totalCentavos % months
  const base = (totalCentavos - remainder) / months
  return Array.from({ length: months }, (_, index) => {
    const dueOn = new Date(Date.UTC(first.getUTCFullYear(), first.getUTCMonth() + index, 1)).toISOString().slice(0, 10)
    return { dueOn, amountCentavos: base + (index < remainder ? 1 : 0) }
  })
}

function InstallmentSchedule({ rows }: { rows: Installment[] }) {
  return <ol className="installment-schedule">{rows.map(row =>
    <li key={row.dueOn}><time dateTime={row.dueOn}>{row.dueOn}</time> <strong>{formatCentavos(row.amountCentavos)}</strong>
      {row.coveredCentavos !== undefined && <small>{formatCentavos(row.coveredCentavos)} covered</small>}</li>)}</ol>
}

export function PaymentPlanOffer({ unitsPath, initialUnit, onClose, onOffered }: {
  unitsPath: string; initialUnit?: Unit; onClose: () => void; onOffered: () => void
}) {
  const dialog = useRef<HTMLDialogElement>(null)
  const [units, setUnits] = useState<Page<Unit>>()
  const [unitId, setUnitId] = useState(initialUnit?.id ?? '')
  const [search, setSearch] = useState('')
  const [months, setMonths] = useState(6)
  const [terms, setTerms] = useState<Terms>()
  const [requestId, setRequestId] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [listError, setListError] = useState('')
  const unitSearch = unitsPath + '/statements?search=' + encodeURIComponent(search)
  const path = unitsPath + '/' + unitId + '/payment-plan'

  useEffect(() => {
    const element = dialog.current
    element?.showModal()
    return () => element?.close()
  }, [])
  useEffect(() => {
    if (initialUnit) return
    let mounted = true
    setUnits(undefined)
    setListError('')
    void get<Page<Unit>>(unitSearch).then(page => { if (mounted) setUnits(page) })
      .catch(cause => { if (mounted) setListError(describe(cause)) })
    return () => { mounted = false }
  }, [initialUnit, unitSearch])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  return <dialog ref={dialog} className="payment-dialog" aria-label="Create a payment plan"
    onCancel={event => { event.preventDefault(); if (!busy) onClose() }}>
    <form onSubmit={event => {
      event.preventDefault()
      void run(async () => {
        if (!terms) {
          setTerms(await get<Terms>(path + '/terms'))
          setRequestId(crypto.randomUUID())
          return
        }
        try {
          await post(path, { id: requestId, months, expectedTotalCentavos: terms.totalCentavos,
            expectedFirstDueOn: terms.firstDueOn, expectedOwnerGrantId: terms.ownerGrantId })
          onOffered()
        } catch (cause) {
          if (cause instanceof ApiError && cause.code === 'plan.terms_changed') setTerms(undefined)
          throw cause
        }
      })
    }}>
      <h2>Create a payment plan</h2>
      {initialUnit ? <p>Unit {initialUnit.code}</p> : <>
        <label className="field">Search units<input type="search" value={search} maxLength={64} disabled={busy}
          onChange={event => { setSearch(event.target.value); setUnitId(''); setTerms(undefined) }} /></label>
        <div className="field">
          <label htmlFor="payment-plan-unit">Unit</label>
          <select id="payment-plan-unit" value={unitId} required disabled={busy || !units}
            onChange={event => { setUnitId(event.target.value); setTerms(undefined) }}>
            <option value="">{units ? 'Choose a unit' : 'Loading units…'}</option>
            {units?.items.map(unit => <option key={unit.id} value={unit.id}>{unit.code}</option>)}
          </select>
        </div>
        {listError && <p role="alert">{listError}</p>}
        {units?.items.length === 0 && <p>No matching units.</p>}
        {units?.nextCursor != null && <button type="button" className="secondary" disabled={busy}
          onClick={() => void run(async () => {
            const next = await get<Page<Unit>>(unitSearch + '&after=' + units.nextCursor)
            setUnits({ ...next, items: [...units.items, ...next.items] })
          })}>Load more units</button>}
      </>}
      <label className="field">Number of months<select value={months} disabled={busy}
        onChange={event => setMonths(Number(event.target.value))}>
        {[3, 6, 12].map(term => <option key={term} value={term}>{term}</option>)}
      </select></label>
      {terms && <>
        <p><strong>{formatCentavos(terms.totalCentavos)}</strong> for unit {terms.unitCode}. The owner can review and accept in Statement.</p>
        {terms.totalCentavos >= months ? <InstallmentSchedule rows={installments({ ...terms, months })} /> :
          <p>Choose a shorter term so every installment has a positive amount.</p>}
      </>}
      {error && <p role="alert" className="message error">{error}</p>}
      <div className="actions">
        <button type="button" className="secondary" disabled={busy} onClick={onClose}>Cancel</button>
        <button disabled={busy || !unitId || !!terms && terms.totalCentavos < months}>{terms ? 'Send offer to owner' : 'Review terms'}</button>
      </div>
    </form>
  </dialog>
}

export function OwnerPaymentPlan({ unitPath }: { unitPath: string }) {
  const path = unitPath + '/payment-plan'
  const [plan, setPlan] = useState<Plan>()
  const [confirmed, setConfirmed] = useState(false)
  const [accepted, setAccepted] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  useEffect(() => {
    let mounted = true
    void get<Plan | undefined>(path).then(result => { if (mounted) setPlan(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [path])
  if (!plan) return error ? <p className="message error" role="alert">{error}</p> : null

  return <section className="review-panel owner-payment-plan" aria-label="Payment plan">
    <h3>Payment plan</h3>
    <p>{formatCentavos(plan.totalCentavos)} over {plan.months} months · {plan.status}</p>
    {plan.progress && <dl className="statement-summary">
      <div><dt>Paid toward plan</dt><dd>{formatCentavos(plan.progress.paidCentavos)}</dd></div>
      {plan.progress.adjustedCentavos > 0 && <div><dt>Dues adjustments</dt><dd>{formatCentavos(plan.progress.adjustedCentavos)}</dd></div>}
      <div><dt>Remaining</dt><dd>{formatCentavos(plan.progress.remainingCentavos)}</dd></div>
      {plan.progress.overdueCentavos > 0 && <div><dt>Overdue</dt><dd>{formatCentavos(plan.progress.overdueCentavos)}</dd></div>}
    </dl>}
    <details><summary>Installment schedule</summary>
      <InstallmentSchedule rows={plan.progress?.installments ?? installments(plan)} /></details>
    {plan.status === 'Awaiting owner acceptance' && <form onSubmit={async event => {
      event.preventDefault()
      if (busy || !confirmed) return
      setBusy(true)
      setError('')
      try {
        await post(path + '/' + plan.id + '/accept', {})
        setAccepted(true)
        setPlan(await get<Plan | undefined>(path))
      } catch (cause) {
        setError(describe(cause))
      } finally { setBusy(false) }
    }}>
      <label className="check"><input type="checkbox" checked={confirmed} disabled={busy}
        onChange={event => setConfirmed(event.target.checked)} /> I agree to the installment amounts and due dates.</label>
      <button disabled={busy || !confirmed}>Accept payment plan</button>
    </form>}
    {accepted && <p role="status">Payment plan accepted.</p>}
    {error && <p role="alert" className="message error">{error}</p>}
  </section>
}

export function PaymentPlans({ tenant }: { tenant: string }) {
  const unitsPath = '/associations/' + tenant + '/units'
  const path = unitsPath + '/payment-plans'
  const [page, setPage] = useState<Page<Plan>>()
  const [creating, setCreating] = useState(false)
  const [withdrawing, setWithdrawing] = useState<string>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')

  useEffect(() => {
    let mounted = true
    void get<Page<Plan>>(path).then(result => { if (mounted) setPage(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [path])

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    setStatus('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  return <>
    <div className="office-heading"><h1>Payment plans</h1><p>Offer installments and track each agreement through completion.</p></div>
    <section className="office-card review-panel" aria-label="Payment plan offers">
      <button type="button" disabled={busy} onClick={() => setCreating(true)}>Create a plan</button>
      {status && <p role="status" className="message">{status}</p>}
      {error && <p role="alert" className="message error">{error}</p>}
      {!page && !error && <p role="status">Loading payment plans…</p>}
      {page?.items.length === 0 && <p>No payment plans yet.</p>}
      {!!page?.items.length && <div className="audit-table-wrap" role="region" aria-label="Plan terms and status" tabIndex={0}>
        <table className="statement-table"><thead><tr><th scope="col">Unit</th><th scope="col">Total</th>
          <th scope="col">Monthly</th><th scope="col">First due</th><th scope="col">Progress</th><th scope="col">Status</th></tr></thead>
          <tbody>{page.items.map(plan => {
            const rows = installments(plan)
            const first = rows[0].amountCentavos
            const last = rows[rows.length - 1].amountCentavos
            return <tr key={plan.id}><td>{plan.unitCode}</td><td>{formatCentavos(plan.totalCentavos)}</td>
              <td>{first === last ? formatCentavos(first) : formatCentavos(last) + '–' + formatCentavos(first)}
                <small>{plan.months} months</small></td>
              <td><time dateTime={plan.firstDueOn}>{plan.firstDueOn}</time></td>
              <td>{plan.progress ? <>
                <progress value={plan.progress.coveredInstallments} max={plan.months}
                  aria-label={`Installments covered for ${plan.unitCode}`} />
                <small>{plan.progress.coveredInstallments} of {plan.months} covered</small>
                {plan.progress.overdueCentavos > 0 && <small>{formatCentavos(plan.progress.overdueCentavos)} overdue</small>}
              </> : '—'}</td>
              <td>{plan.status}
                {plan.acceptedAt && <small>Accepted {new Date(plan.acceptedAt).toLocaleString('en-PH', {
                  timeZone: 'Asia/Manila', dateStyle: 'medium',
                })}</small>}
                {(plan.status === 'Awaiting owner acceptance' || plan.status === 'Expired') && (withdrawing === plan.id ?
                  <div className="actions">
                    <button type="button" className="secondary" disabled={busy} onClick={() => setWithdrawing(undefined)}>Keep offer</button>
                    <button type="button" disabled={busy} onClick={() => void run(async () => {
                      await post(path + '/' + plan.id + '/withdraw', {})
                      setWithdrawing(undefined)
                      setPage(await get<Page<Plan>>(path))
                      setStatus('Offer withdrawn.')
                    })}>Confirm withdrawal</button>
                  </div> : <div><button type="button" className="secondary" disabled={busy}
                    aria-label={`Withdraw offer for ${plan.unitCode}`} onClick={() => setWithdrawing(plan.id)}>Withdraw offer</button></div>)}
              </td></tr>
          })}</tbody></table>
      </div>}
      {page?.nextCursor != null && <button type="button" className="secondary review-refresh" disabled={busy}
        onClick={() => void run(async () => {
          const next = await get<Page<Plan>>(path + '?before=' + page.nextCursor)
          setPage({ ...next, items: [...page.items, ...next.items] })
        })}>Load more plans</button>}
    </section>
    {creating && <PaymentPlanOffer unitsPath={unitsPath} onClose={() => setCreating(false)} onOffered={() => {
      setCreating(false)
      void run(async () => { setPage(await get<Page<Plan>>(path)); setStatus('Plan offered to the owner.') })
    }} />}
  </>
}
