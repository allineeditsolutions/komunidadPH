import { useEffect, useId, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { describe, get, post, projectPath } from './api'
import { complianceDate } from './ComplianceCalendar'
import { formatCentavos } from './money'
import { OfficePaymentDialog } from './OfficePaymentDialog'

type Unit = { unitId: string; code: string; startsOn: string | null; soldOn: string | null;
  monthlyDuesCentavos: number | null; outstandingCentavos: number }
type Inventory = { projectName: string; asOf: string; unsoldUnits: number; soldUnits: number; unclassifiedUnits: number;
  monthlyDuesCentavos: number; outstandingCentavos: number; hasPostedDues: boolean; canEdit: boolean;
  canPostPayment: boolean; canReversePayment: boolean; units: Unit[]; nextCursor: number | null }
type Payment = { id: string; amountCentavos: number; receivedOn: string; method: string; invoiceNumber: string | null; reversed: boolean }

export function DeveloperInventory({ tenant, switcher }: { tenant: string; switcher: ReactNode }) {
  const path = projectPath(tenant) + '/inventory'
  const [page, setPage] = useState<Inventory>()
  const [query, setQuery] = useState('')
  const [activeQuery, setActiveQuery] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const [editing, setEditing] = useState<Unit>()
  const [paying, setPaying] = useState<Unit>()
  const [history, setHistory] = useState<Unit>()

  useEffect(() => {
    let mounted = true
    void get<Inventory>(path).then(value => { if (mounted) setPage(value) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [path])

  async function load(search: string, after = 0) {
    const result = await get<Inventory>(path + '?' + new URLSearchParams({ search, after: String(after) }))
    setPage(previous => after && previous ? { ...result, units: [...previous.units, ...result.units] } : result)
    setActiveQuery(search)
  }

  async function run(action: () => Promise<void>) {
    setBusy(true)
    setError('')
    try { await action() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  function save(unit: Unit, form: FormData) {
    void run(async () => {
      const startsOn = unit.startsOn ? null : form.get('startsOn')
      const soldOn = form.get('soldOn') || null
      await post(path + '/' + unit.unitId, { startsOn, soldOn }, 'PUT')
      setEditing(undefined)
      setMessage(soldOn ? 'Sale date recorded.' : 'Unit added to inventory.')
      await load(activeQuery)
    })
  }

  return <>
    <div className="office-heading selected-project-heading">
      <div><h1>Unsold units</h1>{page && <p>{page.projectName}</p>}</div>{switcher}
    </div>
    {error && !editing && <p className="message error" role="alert">{error}</p>}
    {message && <p className="message" role="status">{message}</p>}
    {!page && !error && <p role="status">Loading inventory…</p>}
    {page && <>
      <div className="dashboard-metrics readiness-metrics">
        <section className="office-card dashboard-metric"><h2>Unsold units</h2><p>{page.unsoldUnits}</p>
          {page.unclassifiedUnits > 0 && <small>{page.unclassifiedUnits} unit{page.unclassifiedUnits === 1 ? '' : 's'} to classify</small>}</section>
        <section className="office-card dashboard-metric"><h2>Latest posted dues for unsold units</h2>
          <p>{page.hasPostedDues ? formatCentavos(page.monthlyDuesCentavos) : '—'}</p></section>
        <section className="office-card dashboard-metric"><h2>Owed to the association</h2><p>{formatCentavos(page.outstandingCentavos)}</p>
          <small>Includes developer charges on units that have since sold</small></section>
      </div>
      <section className="office-card portfolio-table-card" aria-label="Project inventory">
        <form className="unit-toolbar" onSubmit={event => { event.preventDefault(); void run(() => load(query)) }}>
          <label className="field">Find a unit<input type="search" value={query} maxLength={80} onChange={event => setQuery(event.target.value)} /></label>
          <button className="secondary" disabled={busy}>Search</button>
        </form>
        {page.units.length === 0 ? <p>No units found.</p> :
          <div className="audit-table-wrap" role="region" aria-label="Inventory and dues" tabIndex={0}>
            <table className="audit-table portfolio-table" role="table"><thead><tr>
              {['Unit', 'Status', 'Latest posted dues', 'Developer balance', 'Actions'].map(label => <th key={label} scope="col">{label}</th>)}
            </tr></thead><tbody role="rowgroup">{page.units.map(unit => <tr role="row" key={unit.unitId}>
              <th role="rowheader" scope="row">{unit.code}</th>
              <td role="cell" data-label="Status">
                <span className="maintenance-status">{unit.soldOn && unit.soldOn <= page.asOf ? 'Sold' :
                  unit.startsOn ? 'Unsold' : 'Unclassified'}</span>
                {unit.soldOn && <small className="project-registered">Sale effective {complianceDate(unit.soldOn)}</small>}
              </td>
              <td role="cell" data-label="Latest posted dues">{unit.monthlyDuesCentavos == null ? '—' : formatCentavos(unit.monthlyDuesCentavos)}</td>
              <td role="cell" data-label="Developer balance">{formatCentavos(unit.outstandingCentavos)}</td>
              <td role="cell"><div className="actions">
                {page.canEdit && !unit.soldOn && <button className="secondary" type="button" disabled={busy}
                  aria-label={(unit.startsOn ? 'Record sale for ' : 'Classify ') + unit.code}
                  onClick={() => { setEditing(unit); setError(''); setMessage('') }}>{unit.startsOn ? 'Record sale' : 'Classify'}</button>}
                {page.canPostPayment && unit.outstandingCentavos > 0 && <button className="secondary" type="button"
                  aria-label={'Record developer payment for ' + unit.code} onClick={() => setPaying(unit)}>Record payment</button>}
                {unit.startsOn && <button className="secondary" type="button" aria-label={'Payment history for ' + unit.code}
                  onClick={() => setHistory(unit)}>Payment history</button>}
              </div></td>
            </tr>)}</tbody></table>
          </div>}
        {page.nextCursor != null && <button className="secondary" type="button" disabled={busy}
          onClick={() => void run(() => load(activeQuery, page.nextCursor!))}>Show more units</button>}
      </section>
    </>}
    {editing && page && <InventoryDialog title={(editing.startsOn ? 'Record sale' : 'Classify unit') + ' · ' + editing.code}
      busy={busy} onClose={() => { setEditing(undefined); setError('') }}>
      <form onSubmit={event => { event.preventDefault(); save(editing, new FormData(event.currentTarget)) }}>
        {!editing.startsOn && <label className="field">Developer inventory start
          <input name="startsOn" type="date" defaultValue={page.asOf} min="1900-01-01" max={page.asOf} required />
        </label>}
        <label className="field">{editing.startsOn ? 'Effective sale date' : 'Effective sale date (if already sold)'}
          <input name="soldOn" type="date" min={editing.startsOn ?? '1900-01-01'} max="9998-12-31"
            defaultValue={editing.startsOn ? page.asOf : undefined} required={Boolean(editing.startsOn)} />
        </label>
        <p>Charges due from the effective sale date follow the unit’s regular billing setup. Posted developer dues remain payable here.</p>
        {error && <p className="message error" role="alert">{error}</p>}
        <div className="actions">
          <button disabled={busy}>Save inventory</button>
          <button className="secondary" type="button" disabled={busy} onClick={() => { setEditing(undefined); setError('') }}>Cancel</button>
        </div>
      </form>
    </InventoryDialog>}
    {paying && <OfficePaymentDialog unitPath={path + '/' + paying.unitId} unitCode={paying.code} developerDues
      onClose={() => setPaying(undefined)} onPosted={() => {
        setPaying(undefined)
        setHistory(undefined)
        setMessage('Developer payment recorded.')
        void run(() => load(activeQuery))
      }} />}
    {history && page && <InventoryPayments key={history.unitId} path={path + '/' + history.unitId + '/payments'}
      code={history.code} canReverse={page.canReversePayment} onClose={() => setHistory(undefined)}
      onChanged={() => load(activeQuery)} />}
  </>
}

function InventoryPayments({ path, code, canReverse, onClose, onChanged }: {
  path: string; code: string; canReverse: boolean; onClose: () => void; onChanged: () => Promise<void>
}) {
  const [payments, setPayments] = useState<Payment[]>()
  const [reversing, setReversing] = useState<Payment>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  useEffect(() => {
    let mounted = true
    void get<Payment[]>(path).then(value => { if (mounted) setPayments(value) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [path])

  async function reverse(payment: Payment, form: FormData) {
    setBusy(true)
    setError('')
    try {
      await post(path + '/' + payment.id + '/reverse', { reason: form.get('reason') })
      setPayments(await get<Payment[]>(path))
      setReversing(undefined)
      await onChanged()
    } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  return <InventoryDialog title={'Developer payment history for ' + code} busy={busy} onClose={onClose}>
    {error && <p className="message error" role="alert">{error}</p>}
    {!payments && !error && <p role="status">Loading payment history…</p>}
    {payments?.length === 0 && <p>No developer payments recorded.</p>}
    {!!payments?.length && <ul className="readiness-list">{payments.map(payment => <li className="readiness-item" key={payment.id}>
      <div className="readiness-item-heading">
        <div><strong>{formatCentavos(payment.amountCentavos)}</strong> · {payment.method}
          <p>{complianceDate(payment.receivedOn)}{payment.invoiceNumber && ' · ' + payment.invoiceNumber}</p>
        </div>
        {payment.reversed ? <span className="maintenance-status">Reversed</span> : canReverse &&
          <button className="secondary" type="button" disabled={busy} onClick={() => setReversing(payment)}>Reverse payment</button>}
      </div>
      {reversing?.id === payment.id && <form className="readiness-edit" onSubmit={event => {
        event.preventDefault(); void reverse(payment, new FormData(event.currentTarget))
      }}>
        <label className="field">Reason for reversal<input name="reason" required maxLength={240} /></label>
        <div className="actions"><button disabled={busy}>Confirm reversal</button>
          <button className="secondary" type="button" disabled={busy} onClick={() => setReversing(undefined)}>Cancel</button></div>
      </form>}
    </li>)}</ul>}
    <button className="secondary inventory-section" type="button" disabled={busy} onClick={onClose}>Close history</button>
  </InventoryDialog>
}

function InventoryDialog({ title, busy, onClose, children }: {
  title: string; busy: boolean; onClose: () => void; children: ReactNode
}) {
  const dialog = useRef<HTMLDialogElement>(null)
  const heading = useId()
  useEffect(() => { dialog.current?.showModal() }, [])
  return <dialog ref={dialog} aria-labelledby={heading} className="office-card project-dialog"
    onCancel={event => { event.preventDefault(); if (!busy) onClose() }}>
    <h2 id={heading}>{title}</h2>
    {children}
  </dialog>
}
