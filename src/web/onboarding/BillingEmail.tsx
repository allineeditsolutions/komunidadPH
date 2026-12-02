import { useState } from 'react'
import { describe, get, post } from './api'

type Contact = { verified: boolean; pending: boolean }

const instructions = {
  Billing: 'Verify an email address to receive deposit decision notices.',
  Compliance: 'Verify your association email to receive compliance reminders.',
  Announcement: 'Verify your association email to receive announcements and emergency notices.',
  Privacy: 'Verify your association email before requesting email updates for a privacy request.',
}

export function BillingEmail({ path, purpose = 'Billing' }: { path: string; purpose?: keyof typeof instructions }) {
  const [contact, setContact] = useState<Contact>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')

  async function run(action: () => Promise<string | void>) {
    setBusy(true)
    setError('')
    setStatus('')
    try {
      const message = await action()
      setContact(await get<Contact>(path))
      setStatus(message ?? '')
    } catch (cause) { setError(describe(cause)) } finally { setBusy(false) }
  }

  return <details className="unit-billing" onToggle={event => {
    if (event.currentTarget.open && !contact && !busy) void run(async () => {})
  }}>
    <summary>{purpose} email</summary>
    {contact && <>
      <p>{contact.verified ? 'An email is verified for this association.' : instructions[purpose]}</p>
      <p>Association notices share this verified address. Privacy request email is optional for each request.</p>
      <form className="opening-upload" onSubmit={event => {
        event.preventDefault()
        const email = new FormData(event.currentTarget).get('email')
        void run(async () => {
          const result = await post<{ submitted: boolean }>(path + '/verify', { email })
          return result.submitted ? 'Verification code sent to the mail relay.' : 'The mail relay did not confirm sending the verification code.'
        })
      }}>
        <label className="field">{purpose} email address<input name="email" type="email" maxLength={254} required disabled={busy} /></label>
        <button disabled={busy}>Send verification code</button>
      </form>
      {contact.pending && <form className="opening-upload" onSubmit={event => {
        event.preventDefault()
        const code = new FormData(event.currentTarget).get('code')
        void run(async () => {
          await post(path + '/confirm', { code })
          return purpose + ' email verified.'
        })
      }}>
        <label className="field">Email verification code<input name="code" autoComplete="one-time-code" maxLength={32} required disabled={busy} /></label>
        <button disabled={busy}>Verify {purpose.toLowerCase()} email</button>
      </form>}
      {(contact.verified || contact.pending) && <button type="button" className="secondary" disabled={busy} onClick={() => void run(async () => {
        await post(path, {}, 'DELETE')
        return purpose + ' email removed.'
      })}>Remove {purpose.toLowerCase()} email</button>}
    </>}
    {!contact && busy && <p role="status">Loading email settings…</p>}
    {status && <p className="message" role="status">{status}</p>}
    {error && <p className="message error" role="alert">{error}</p>}
  </details>
}
