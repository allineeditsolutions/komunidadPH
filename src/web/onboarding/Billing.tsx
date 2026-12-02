import { useEffect, useState } from 'react'
import { ApiError, describe, get, post, postFile } from './api'
import { formatCentavos, parseCentavos } from './money'
import { PenaltyRun } from './PenaltyRun'

type Page<T> = { items: T[]; nextCursor: number | null }
type Rate = { id: string; target: string; basis: string; rateClass: string | null; amountCentavos: number;
  effectiveFrom: string; status: string; canDecide: boolean; resolutionSha256: string | null }
type RatePage = { today: string; rates: Page<Rate> }
type Line = { spaceId: string | null; code: string; target: string; rateClass: string | null; basis: string | null;
  rateCentavos: number | null; quantity: number | null; amountCentavos: number | null; issue: string | null }
type PreviewUnit = { unitId: string; code: string; lines: Line[]; totalCentavos: number | null; issue: string | null; developerLiable?: boolean }
type Preview = { asOf: string; units: Page<PreviewUnit> }
type PostedRun = { id: string; dueOn: string; unitCount: number; entryCount: number; totalCentavos: number; scheduled: boolean }
type DeliveryReceipt = { delivered: number; alreadyDelivered: number; noRecipient: number }
type EmailReceipt = { submitted: number; unconfirmed: number; previouslyAttempted: number; awaitingVerifiedEmail: number; remaining: number }
type SmsReceipt = { submitted: number; unconfirmed: number; skipped: number; previouslyAttempted: number; remaining: number }
type RunReview = { dueOn: string; reviewHash: string | null; postedRun: PostedRun | null;
  entryCount: number; blockedUnitCount: number; totalCentavos: number | null; units: PreviewUnit[] }

const targets = ['Unit', 'Parking', 'Storage', 'Other']
const basisLabels: Record<string, string> = { Flat: 'Flat', PerSqm: 'Per square meter', PerClass: 'Per class', PerShare: 'Per share' }
const statuses: Record<string, string> = { pending: 'Pending approval', approved: 'Approved', scheduled: 'Scheduled', declined: 'Declined' }
const lineIssues: Record<string, string> = {
  'billing.missing_rate': 'No approved rate for this item on the preview date.',
  'billing.missing_area': 'Add an area before using this rate.',
  'billing.missing_share': 'Add a share weight before using this rate.',
  'billing.amount_out_of_range': 'The calculated amount exceeds the supported range.',
}

export function Billing({ tenant, canPropose, canPost }: { tenant: string; canPropose: boolean; canPost: boolean }) {
  const path = '/associations/' + tenant + '/billing'
  const ratesPath = path + '/rates'
  const [rates, setRates] = useState<RatePage>()
  const [preview, setPreview] = useState<Preview>()
  const [review, setReview] = useState<RunReview>()
  const [delivery, setDelivery] = useState<DeliveryReceipt>()
  const [emailDelivery, setEmailDelivery] = useState<EmailReceipt>()
  const [smsDelivery, setSmsDelivery] = useState<SmsReceipt>()
  const [decision, setDecision] = useState<Rate>()
  const [target, setTarget] = useState('Unit')
  const [basis, setBasis] = useState('Flat')
  const [pendingOnly, setPendingOnly] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')
  const historyPath = ratesPath + '?pendingOnly=' + pendingOnly

  useEffect(() => {
    let mounted = true
    void get<RatePage>(historyPath).then(result => { if (mounted) setRates(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [historyPath])

  async function run(action: () => Promise<void>, message = '') {
    setBusy(true)
    setStatus('')
    setError('')
    try {
      await action()
      setStatus(message)
    } catch (cause) {
      setError(describe(cause))
    } finally {
      setBusy(false)
    }
  }

  function previewPath(asOf: string, after?: number | null) {
    return path + '/preview?asOf=' + encodeURIComponent(asOf) + (after == null ? '' : '&after=' + after)
  }

  return <>
    <div className="office-heading"><h1>Billing</h1><p>Review upcoming dues and manage the rates used to calculate them.</p></div>
    {error && <p className="message error" role="alert">{error}</p>}
    {status && <p className="message" role="status">{status}</p>}
    {!rates && !error && <p role="status">Loading billing rates…</p>}
    {rates && <div className="review-panels">
      <section className="office-card review-panel">
        <h2>Monthly billing run</h2>
        <p>Review every unit and active space for the due date. The treasurer can post one dues run per month.</p>
        <form className="opening-upload" onSubmit={event => {
          event.preventDefault()
          const dueOn = String(new FormData(event.currentTarget).get('dueOn'))
          void run(async () => {
            setReview(undefined)
            setDelivery(undefined)
            setEmailDelivery(undefined)
            setSmsDelivery(undefined)
            setReview(await get<RunReview>(path + '/runs/review?dueOn=' + encodeURIComponent(dueOn)))
          })
        }}>
          <label className="field">Due date<input type="date" name="dueOn" defaultValue={rates.today} required
            onChange={() => setReview(undefined)} disabled={busy} /></label>
          <button disabled={busy}>Review monthly run</button>
        </form>
        {review && <div className="billing-preview">
          {review.postedRun ? <div className="message">
            <strong>Run posted for {review.postedRun.dueOn}</strong>
            {review.postedRun.scheduled && <p>Posted by scheduled billing</p>}
            <p>{review.postedRun.unitCount} units · {review.postedRun.entryCount} charges · {formatCentavos(review.postedRun.totalCentavos)}</p>
            {canPost && <div className="actions">
              <button type="button" disabled={busy} onClick={() => void run(async () => {
                setDelivery(await post<DeliveryReceipt>(path + '/runs/' + review.postedRun!.id + '/deliver-statements', {}))
              })}>Deliver statements</button>
              <button className="secondary" type="button" disabled={busy} onClick={() => void run(async () => {
                setEmailDelivery(await post<EmailReceipt>(path + '/runs/' + review.postedRun!.id + '/email-statements', {}))
              })}>{emailDelivery?.remaining ? 'Email next batch' : 'Email delivered statements'}</button>
              <button className="secondary" type="button" disabled={busy} onClick={() => void run(async () => {
                setSmsDelivery(await post<SmsReceipt>(path + '/runs/' + review.postedRun!.id + '/sms-statements', {}))
              })}>{smsDelivery?.remaining ? 'Text next batch' : 'Text delivered statements'}</button>
            </div>}
            {delivery && <p role="status">{delivery.delivered} delivered · {delivery.alreadyDelivered} already delivered · {delivery.noRecipient} awaiting an eligible recipient</p>}
            {emailDelivery && <p role="status">{emailDelivery.submitted} submitted to relay · {emailDelivery.unconfirmed} unconfirmed
              {' · '}{emailDelivery.previouslyAttempted} previously attempted · {emailDelivery.awaitingVerifiedEmail} awaiting verified email
              {' · '}{emailDelivery.remaining} ready for the next batch</p>}
            {smsDelivery && <p role="status">SMS · {smsDelivery.submitted} submitted to gateway · {smsDelivery.unconfirmed} unconfirmed
              {' · '}{smsDelivery.skipped} skipped · {smsDelivery.previouslyAttempted} previously attempted
              {' · '}{smsDelivery.remaining} ready for the next batch</p>}
          </div> : <>
            <h3>Charges due {review.dueOn}</h3>
            {!review.units.length ? <p>No units to bill.</p> : review.totalCentavos == null ?
              <p role="status">{review.blockedUnitCount ? `${review.blockedUnitCount} units require review.` : 'The run total exceeds the supported range.'}</p>
              : <p>{review.units.length} units · {review.entryCount} charges · {formatCentavos(review.totalCentavos)}</p>}
            <DuesUnits units={review.units} />
            {canPost && review.reviewHash && <button disabled={busy} type="button" onClick={() => void run(async () => {
              const postedRun = await post<PostedRun>(path + '/runs', { dueOn: review.dueOn, reviewHash: review.reviewHash })
              setReview({ ...review, postedRun, reviewHash: null })
            }, 'Monthly dues posted.')}>Post reviewed dues</button>}
          </>}
        </div>}
      </section>
      {canPost && <PenaltyRun billingPath={path} />}
      <section className="office-card review-panel">
        <h2>Dues preview</h2>
        <p>Uses approved rates for the selected date and current unit and space details.</p>
        <form className="opening-upload" onSubmit={event => {
          event.preventDefault()
          const asOf = String(new FormData(event.currentTarget).get('asOf'))
          void run(async () => setPreview(await get<Preview>(previewPath(asOf))))
        }}>
          <label className="field">Preview date<input type="date" name="asOf" defaultValue={rates.today} required /></label>
          <button disabled={busy}>Preview dues</button>
        </form>
        {preview && <div className="billing-preview">
          <h3>Preview for {preview.asOf}</h3>
          {!preview.units.items.length && <p>No units to preview.</p>}
          <DuesUnits units={preview.units.items} />
          {preview.units.nextCursor != null && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
            const next = await get<Preview>(previewPath(preview.asOf, preview.units.nextCursor))
            setPreview({ ...next, units: { ...next.units, items: [...preview.units.items, ...next.units.items] } })
          })}>Load more preview units</button>}
        </div>}
      </section>
      <section className="office-card review-panel">
        <h2>Rate rules</h2>
        {canPropose && <details className="billing-rule-form">
          <summary>Propose a rate</summary>
          <form onSubmit={event => {
            event.preventDefault()
            const form = event.currentTarget
            const data = new FormData(form)
            const amountCentavos = parseCentavos(String(data.get('amount')))
            void run(async () => {
              if (!Number.isSafeInteger(amountCentavos) || amountCentavos < 0 || amountCentavos > 9_000_000_000_000) {
                throw new ApiError(400, 'billing.invalid_amount')
              }
              await post(ratesPath, { target, basis, rateClass: data.get('rateClass') || null, amountCentavos, effectiveFrom: data.get('date') })
              form.reset()
              setRates(await get<RatePage>(historyPath))
            }, 'Rate proposed for approval.')
          }}>
            <div className="grid">
              <div className="field"><label htmlFor="rate-target">Charge target</label><select id="rate-target" value={target}
                onChange={event => {
                  setTarget(event.target.value)
                  if (event.target.value !== 'Unit' && basis === 'PerShare') setBasis('Flat')
                }}>{targets.map(item => <option key={item}>{item}</option>)}</select></div>
              <div className="field"><label htmlFor="rate-basis">Calculation basis</label><select id="rate-basis" value={basis}
                onChange={event => setBasis(event.target.value)}>
                {Object.entries(basisLabels).filter(([value]) => target === 'Unit' || value !== 'PerShare')
                  .map(([value, label]) => <option key={value} value={value}>{label}</option>)}
              </select></div>
            </div>
            <label className="field">Rate class<input name="rateClass" maxLength={64} required={basis === 'PerClass'} /></label>
            <div className="grid">
              <label className="field">Rate (PHP)<input name="amount" inputMode="decimal" pattern="[0-9]+([.][0-9]{1,2})?" required /></label>
              <label className="field">Effective from<input name="date" type="date" min={rates.today} required /></label>
            </div>
            <button disabled={busy}>Submit rate for approval</button>
          </form>
        </details>}
        <label className="check"><input type="checkbox" checked={pendingOnly} disabled={busy} onChange={event => {
          setDecision(undefined)
          setPendingOnly(event.target.checked)
        }} />Pending rates only</label>
        {rates.rates.items.length === 0 ? <p>{pendingOnly ? 'No rates awaiting approval.' : 'No rate rules recorded.'}</p>
          : <ul className="invites">{rates.rates.items.map(rate => <li key={rate.id}>
            <div><strong>{rate.target} · {rate.rateClass ?? 'Default'} · {formatCentavos(rate.amountCentavos)}</strong>
              <small>{basisLabels[rate.basis]} · Effective {rate.effectiveFrom} · {statuses[rate.status]}</small>
              {rate.resolutionSha256 && <a className="resolution-link" href={'/api/v1' + ratesPath + '/' + rate.id + '/resolution'}
                download="board-resolution.pdf">Download board resolution</a>}
            </div>
            {rate.canDecide && <button className="secondary" type="button" disabled={busy} onClick={() => setDecision(rate)}>Review rate</button>}
          </li>)}</ul>}
        {decision && <form className="message" key={decision.id} onSubmit={event => {
          event.preventDefault()
          const file = new FormData(event.currentTarget).get('resolution')
          void run(async () => {
            if (!(file instanceof File) || !file.size) throw new ApiError(400, 'settings.resolution_invalid')
            if (file.size > 5 * 1024 * 1024) throw new ApiError(400, 'settings.resolution_too_large')
            await postFile(ratesPath + '/' + decision.id + '/approve', file, 'application/pdf')
            setDecision(undefined)
            setPreview(undefined)
            setReview(undefined)
            setRates(await get<RatePage>(historyPath))
          }, 'Rate approved.')
        }}>
          <strong>{decision.target} · {decision.rateClass ?? 'Default'} · {formatCentavos(decision.amountCentavos)} · {basisLabels[decision.basis]} · {decision.effectiveFrom}</strong>
          <label className="field">Board resolution (PDF, up to 5 MB)<input name="resolution" type="file" accept=".pdf,application/pdf" required /></label>
          <div className="actions">
            <button type="submit" disabled={busy}>Approve rate</button>
            <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
              await post(ratesPath + '/' + decision.id + '/decline', {})
              setDecision(undefined)
              setRates(await get<RatePage>(historyPath))
            }, 'Rate declined.')}>Decline rate</button>
            <button type="button" className="secondary" disabled={busy} onClick={() => setDecision(undefined)}>Cancel</button>
          </div>
        </form>}
        {rates.rates.nextCursor != null && <button className="secondary" type="button" disabled={busy} onClick={() => void run(async () => {
          const next = await get<RatePage>(historyPath + '&before=' + rates.rates.nextCursor)
          setRates({ ...next, rates: { ...next.rates, items: [...rates.rates.items, ...next.rates.items] } })
        })}>Load more rate rules</button>}
      </section>
    </div>}
  </>
}

function DuesUnits({ units }: { units: PreviewUnit[] }) {
  return <>{units.map(unit => <details key={unit.unitId}>
    <summary>{unit.code} · {unit.totalCentavos == null ? 'Review required' : formatCentavos(unit.totalCentavos)}
      {unit.developerLiable && <> · Developer dues</>}</summary>
    {unit.issue && <p>{lineIssues[unit.issue]}</p>}
    <ul className="invites">
      {unit.lines.map(line => <li key={line.spaceId ?? 'unit'}>
        <div><strong>{line.target} {line.code}</strong>
          <small>{[line.rateClass, line.basis && basisLabels[line.basis], line.rateCentavos != null && formatCentavos(line.rateCentavos),
            line.quantity != null && line.quantity !== 1 && `× ${line.quantity}`].filter(Boolean).join(' · ')}</small>
          {line.issue && <small>{lineIssues[line.issue]}</small>}
        </div>
        {line.amountCentavos != null && <strong>{formatCentavos(line.amountCentavos)}</strong>}
      </li>)}
    </ul>
  </details>)}</>
}
