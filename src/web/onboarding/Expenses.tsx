import { useEffect, useRef, useState } from 'react'
import { ApiError, describe, get, post, readBase64 } from './api'
import { formatCentavos, parseCentavos } from './money'

type Expense = { id: string; expenseOn: string; category: string; fund: string; payee: string; amountCentavos: number;
  status: 'Pending' | 'Needs board approval' | 'Approved' | 'Rejected'; canDecide: boolean; decisionReason: string | null }
type ExpensePage = { today: string; approvalLimitCentavos: number; expenses: { items: Expense[]; nextCursor: number | null } }
type Action = { requestId: string } | { expense: Expense; approved: boolean }
const categories = ['Security', 'Garbage collection', 'Streetlights and power', 'Admin and office',
  'Repairs and maintenance', 'Reserve contribution', 'Capital project']

export function Expenses({ tenant, canSubmit = false, boardQueue = false }: { tenant: string; canSubmit?: boolean; boardQueue?: boolean }) {
  const path = '/associations/' + tenant + '/expenses'
  const listPath = path + '?boardQueue=' + boardQueue
  const [page, setPage] = useState<ExpensePage>()
  const [action, setAction] = useState<Action>()
  const [busy, setBusy] = useState(false)
  const [status, setStatus] = useState('')
  const [error, setError] = useState('')
  const dialog = useRef<HTMLDialogElement>(null)
  const editing = action && 'requestId' in action
  const decision = action && 'expense' in action ? action : undefined
  const dialogTitle = decision ? decision.approved ? 'Approve expense' : 'Reject expense' : 'Add expense'

  useEffect(() => {
    let mounted = true
    void get<ExpensePage>(listPath).then(value => { if (mounted) setPage(value) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [listPath])
  useEffect(() => {
    const element = dialog.current
    if (action) element?.showModal()
    return () => element?.close()
  }, [action])

  async function run(work: () => Promise<void>) {
    setBusy(true)
    setError('')
    setStatus('')
    try { await work() } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  function open(next?: Action) {
    setError('')
    setStatus('')
    setAction(next)
  }

  return <>
    {!boardQueue && <div className="office-heading"><h1>Expenses</h1>
      {page && <p>Expenses above {formatCentavos(page.approvalLimitCentavos)} require board approval.</p>}
    </div>}
    <section className="office-card review-panel" aria-label={boardQueue ? 'Expenses above the limit' : 'Expense register'}>
      {boardQueue && <h2>Expenses above the limit</h2>}
      {canSubmit && <button type="button" disabled={!page || busy}
        onClick={() => open({ requestId: crypto.randomUUID() })}>Add expense</button>}
      {status && <p className="message" role="status">{status}</p>}
      {error && !action && <p className="message error" role="alert">{error}</p>}
      {!page && !error && <p role="status">Loading expenses…</p>}
      {page?.expenses.items.length === 0 && <p>{boardQueue ? 'No expenses awaiting board approval.' : 'No expenses recorded.'}</p>}
      {!!page?.expenses.items.length && <div className="audit-table-wrap" role="region" aria-label="Recorded expenses" tabIndex={0}>
        <table className="statement-table">
          <thead><tr><th scope="col">Date</th><th scope="col">Category</th><th scope="col">Payee</th><th scope="col">Fund</th>
            <th scope="col">Amount</th><th scope="col">Status</th><th scope="col">Actions</th></tr></thead>
          <tbody>{page.expenses.items.map(expense => <tr key={expense.id}>
            <td><time dateTime={expense.expenseOn}>{expense.expenseOn}</time></td><td>{expense.category}</td>
            <td>{expense.payee}</td><td>{expense.fund}</td><td>{formatCentavos(expense.amountCentavos)}</td>
            <td>{expense.status}{expense.decisionReason && <small>{expense.decisionReason}</small>}</td>
            <td><a href={'/api/v1' + path + '/' + expense.id + '/evidence'} download
              aria-label={`Download evidence for ${expense.payee}`}>Evidence</a>
              {expense.canDecide && <div className="actions">
                <button type="button" disabled={busy} onClick={() => open({ expense, approved: true })}>
                  {expense.status === 'Needs board approval' ? 'Approve as board' : 'Approve'}</button>
                <button type="button" className="secondary" disabled={busy}
                  onClick={() => open({ expense, approved: false })}>Reject</button>
              </div>}
            </td>
          </tr>)}</tbody>
        </table>
      </div>}
      {page?.expenses.nextCursor != null && <button type="button" className="secondary review-refresh" disabled={busy}
        onClick={() => void run(async () => {
          const next = await get<ExpensePage>(listPath + '&before=' + page.expenses.nextCursor)
          setPage({ ...next, expenses: { ...next.expenses, items: [...page.expenses.items, ...next.expenses.items] } })
        })}>Load more expenses</button>}
    </section>
    {action && <dialog className="payment-dialog" ref={dialog} aria-label={dialogTitle}
      onCancel={event => { event.preventDefault(); if (!busy) open() }}>
      <form onSubmit={event => {
        event.preventDefault()
        const form = new FormData(event.currentTarget)
        void run(async () => {
          if ('requestId' in action) {
            const file = form.get('evidence')
            const amount = String(form.get('amount'))
            if (!(file instanceof File) || !file.size || file.size > 2 * 1024 * 1024) throw new ApiError(400, 'expense.invalid_evidence')
            await post(path, { id: action.requestId, expenseOn: form.get('expenseOn'), category: form.get('category'),
              fund: form.get('fund'), payee: form.get('payee'), amountCentavos: parseCentavos(amount), evidence: await readBase64(file) })
          } else {
            await post(path + '/' + action.expense.id + '/decision', { approved: action.approved, reason: form.get('reason') })
          }
          setAction(undefined)
          setStatus('requestId' in action ? 'Expense recorded.' : action.approved ? 'Expense approved.' : 'Expense rejected.')
          setPage(await get<ExpensePage>(listPath))
        })
      }}>
        <h2>{dialogTitle}</h2>
        {editing && <>
          <label className="field">Expense date<input type="date" name="expenseOn" defaultValue={page?.today} max={page?.today} required /></label>
          <div className="field"><label htmlFor="expense-category">Category</label>
            <select name="category" id="expense-category">{categories.map(category => <option key={category}>{category}</option>)}</select></div>
          <div className="field"><label htmlFor="expense-fund">Fund</label>
            <select name="fund" id="expense-fund"><option>Operating</option><option>Reserve</option></select></div>
          <label className="field">Payee<input name="payee" maxLength={120} required /></label>
          <label className="field">Amount (PHP)<input name="amount" inputMode="decimal" pattern="[0-9]+(\.[0-9]{1,2})?" required /></label>
          <label className="field">Receipt or invoice (PNG, JPEG, PDF up to 2 MB)
            <input type="file" name="evidence" accept="image/png,image/jpeg,application/pdf" required /></label>
        </>}
        {decision && <p>{decision.expense.payee} · {decision.expense.fund} · {formatCentavos(decision.expense.amountCentavos)}</p>}
        {decision && !decision.approved && <label className="field">Reason for rejection<textarea name="reason" maxLength={240} required /></label>}
        {error && <p className="message error" role="alert">{error}</p>}
        <div className="actions">
          <button type="button" className="secondary" disabled={busy} onClick={() => open()}>Cancel</button>
          <button disabled={busy}>{editing ? 'Save expense' : 'Record decision'}</button>
        </div>
      </form>
    </dialog>}
  </>
}
