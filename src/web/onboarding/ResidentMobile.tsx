import { useState } from 'react'
import { ApiError, describe, post } from './api'

export type MobileStatus = { verified: string | null; pending: string | null; statementSmsEnabled?: boolean }

export function ResidentMobile({ path, contact, available, refresh }: {
  path: string; contact?: MobileStatus | null; available: boolean; refresh: () => Promise<void>
}) {
  const [busy, setBusy] = useState(false)
  const [status, setStatus] = useState('')
  const [error, setError] = useState('')

  async function run(action: () => Promise<string>) {
    setBusy(true)
    setError('')
    setStatus('')
    try {
      const message = await action()
      await refresh()
      setStatus(message)
    } catch (cause) {
      setError(describe(cause))
      if (cause instanceof ApiError && cause.code === 'resident_mobile.invalid_code') await refresh().catch(() => {})
    } finally { setBusy(false) }
  }

  return <section className="office-card resident-profile-requests resident-mobile" aria-labelledby="resident-mobile-heading">
    <h2 id="resident-mobile-heading">Association mobile number</h2>
    <p>{contact?.verified ? `Verified mobile ${contact.verified}` : 'No mobile number verified for this association.'}</p>
    <div className="dashboard-row resident-statement-sms">
      <div><strong id="statement-sms-label">Statement SMS alerts</strong>
        <p id="statement-sms-help">{contact?.verified ? 'Optional sign-in reminder when a statement is available.'
          : 'Verify your association mobile number to enable alerts.'}</p></div>
      <button type="button" className="profile-switch" role="switch" aria-checked={Boolean(contact?.statementSmsEnabled)}
        aria-labelledby="statement-sms-label" aria-describedby="statement-sms-help" disabled={busy || !contact?.verified}
        onClick={() => void run(async () => {
          const enabled = !contact?.statementSmsEnabled
          await post(path + '/statement-sms', { enabled }, 'PUT')
          return enabled ? 'Statement SMS alerts enabled.' : 'Statement SMS alerts turned off.'
        })} />
    </div>
    {!available && <p>SMS verification is currently unavailable.</p>}
    {available && <form className="opening-upload" onSubmit={event => {
      event.preventDefault()
      const form = event.currentTarget
      const number = new FormData(form).get('number')
      void run(async () => {
        const result = await post<{ submitted: boolean }>(path + '/verify', { number })
        form.reset()
        return result.submitted ? 'Verification code sent. It expires in 10 minutes.'
          : 'The SMS sender did not confirm submission. You can still enter the code if it arrives.'
      })
    }}>
      <label className="field">Philippine mobile number<input name="number" type="tel" maxLength={32}
        placeholder="09XXXXXXXXX" required disabled={busy} /></label>
      <button type="submit" className="secondary" disabled={busy}>Send SMS code</button>
    </form>}
    {contact?.pending && <form className="opening-upload" key={contact.pending} onSubmit={event => {
      event.preventDefault()
      const code = new FormData(event.currentTarget).get('code')
      void run(async () => {
        await post(path + '/confirm', { code })
        return 'Mobile number verified for this association.'
      })
    }}>
      <label className="field">SMS verification code for {contact.pending}<input name="code" inputMode="numeric"
        autoComplete="one-time-code" maxLength={8} pattern="[0-9]{8}" required disabled={busy} /></label>
      <button type="submit" disabled={busy}>Verify mobile number</button>
    </form>}
    {(contact?.verified || contact?.pending) && <div className="actions">
      <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
        await post(path, {}, 'DELETE')
        return 'Association mobile number removed.'
      })}>Remove association mobile number</button>
    </div>}
    {status && <p className="message" role="status">{status}</p>}
    {error && <p className="message error" role="alert">{error}</p>}
  </section>
}
