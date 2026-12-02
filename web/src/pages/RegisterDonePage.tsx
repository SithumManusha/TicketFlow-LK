import { useState } from 'react'
import { Link, useLocation } from 'react-router'
import { api } from '../api/client'
import { Alert, PageTitle } from '../components/Ui'

/** "Check your inbox" page shown after signing up, with a resend button. */
export function RegisterDonePage() {
  const email = (useLocation().state as { email?: string } | null)?.email
  const [resent, setResent] = useState(false)

  const resend = async () => {
    if (!email) return
    await api('/api/auth/resend-confirmation', { method: 'POST', body: { email }, auth: false })
    setResent(true)
  }

  return (
    <div className="mx-auto max-w-md text-center">
      <PageTitle>Check your email</PageTitle>
      <div className="card space-y-4 p-6 text-left">
        <p>
          We sent a confirmation link to <strong>{email ?? 'your email address'}</strong>. Click it, then log in.
        </p>
        <Alert kind="info">
          In development every email lands in Mailpit:{' '}
          <a className="font-semibold underline" href="http://localhost:8025" target="_blank" rel="noreferrer">
            http://localhost:8025
          </a>
        </Alert>
        {email && (
          <button type="button" className="btn-secondary" onClick={resend} disabled={resent}>
            {resent ? 'Sent again ✓' : 'Resend the email'}
          </button>
        )}
        <p>
          <Link to="/login" className="font-semibold text-indigo-700">
            Go to login →
          </Link>
        </p>
      </div>
    </div>
  )
}
