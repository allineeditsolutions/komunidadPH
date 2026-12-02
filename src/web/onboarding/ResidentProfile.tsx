import { useEffect, useState } from 'react'
import { describe, get, post } from './api'
import type { PrivacyRequestKind } from './PrivacyRequests'
import { ResidentMobile } from './ResidentMobile'
import type { MobileStatus } from './ResidentMobile'

type Profile = { accountName: string; unitCodes: string[]; maskedMobile: string | null;
  maskedEmail: string | null; communityUpdates: boolean; associationMobile?: MobileStatus | null;
  mobileVerificationAvailable?: boolean }

export function ResidentProfile({ tenant, association, onRequest }: {
  tenant: string; association: string; onRequest: (kind: PrivacyRequestKind) => void
}) {
  const [profile, setProfile] = useState<Profile>()
  const [attempt, setAttempt] = useState(0)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const path = '/associations/' + tenant + '/resident-profile'

  useEffect(() => {
    let mounted = true
    void get<Profile>(path).then(result => { if (mounted) setProfile(result) })
      .catch(cause => { if (mounted) setError(describe(cause)) })
    return () => { mounted = false }
  }, [path, attempt])

  async function toggleCommunityUpdates() {
    if (!profile) return
    const communityUpdates = !profile.communityUpdates
    setSaving(true)
    setError('')
    setNotice('')
    try {
      await post(path + '/consent', { communityUpdates }, 'PUT')
      setProfile(current => current && { ...current, communityUpdates })
      setNotice(communityUpdates ? 'Community updates enabled.' : 'Community updates turned off.')
    } catch (cause) { setError(describe(cause)) } finally { setSaving(false) }
  }

  return <>
    <div className="office-heading"><h1>My profile and privacy</h1><p>{association}</p></div>
    {error && <p role="alert" className="message error">{error}</p>}
    {!profile && (error ? <button type="button" className="secondary" onClick={() => {
      setError('')
      setAttempt(value => value + 1)
    }}>Retry profile</button> : <p role="status">Loading profile…</p>)}
    {profile && <div className="dashboard-panels resident-profile">
      <section className="office-card" aria-labelledby="profile-details">
        <h2 id="profile-details">Account details</h2>
        <dl>
          <div className="dashboard-row"><dt>Account name</dt><dd>{profile.accountName}</dd></div>
          <div className="dashboard-row"><dt>{profile.unitCodes.length === 1 ? 'Unit' : 'Units'}</dt>
            <dd>{profile.unitCodes.length ? profile.unitCodes.join(', ') : 'No linked units'}</dd></div>
          <div className="dashboard-row"><dt>Account mobile</dt><dd>{profile.maskedMobile ?? 'No verified mobile'}</dd></div>
          <div className="dashboard-row"><dt>Email</dt><dd>{profile.maskedEmail ?? 'No verified email'}</dd></div>
        </dl>
      </section>
      <section className="office-card" aria-labelledby="profile-preferences">
        <h2 id="profile-preferences">Communication preferences</h2>
        <div className="dashboard-row">
          <div><strong>Dues and safety notices</strong><p>Part of your membership.</p></div>
          <span className="profile-always-on">Always on</span>
        </div>
        <div className="dashboard-row">
          <div><strong id="community-label">Community events and promos</strong>
            <p id="community-help">Optional updates by SMS when you have a verified association mobile number.</p></div>
          <button type="button" className="profile-switch" role="switch" aria-checked={profile.communityUpdates}
            aria-labelledby="community-label" aria-describedby="community-help" disabled={saving}
            onClick={() => void toggleCommunityUpdates()} />
        </div>
        {notice && <p role="status" className="message">{notice}</p>}
      </section>
    </div>}
    {profile && <ResidentMobile path={path + '/mobile'} contact={profile.associationMobile}
      available={Boolean(profile.mobileVerificationAvailable)} refresh={async () => {
        const updated = await get<Profile>(path)
        setProfile(current => current && { ...current, associationMobile: updated.associationMobile,
          mobileVerificationAvailable: updated.mobileVerificationAvailable })
      }} />}
    <section className="office-card resident-profile-requests" aria-labelledby="profile-requests">
      <h2 id="profile-requests">Privacy requests</h2>
      <div className="actions">
        <button type="button" className="secondary" onClick={() => onRequest('Correction')}>Correct my details</button>
        <button type="button" className="secondary" onClick={() => onRequest('Export')}>Export my data</button>
      </div>
    </section>
  </>
}
