import { useState } from 'react'
import { Trans, useTranslation } from 'react-i18next'
import { Link, useLocation } from 'react-router'
import { api } from '../api/client'
import { Alert, PageTitle } from '../components/ui'

/** "Check your inbox" page shown after signing up, with a resend button. */
export function RegisterDonePage() {
  const email = (useLocation().state as { email?: string } | null)?.email
  const [resent, setResent] = useState(false)
  const { t } = useTranslation()

  const resend = async () => {
    if (!email) return
    await api('/api/auth/resend-confirmation', { method: 'POST', body: { email }, auth: false })
    setResent(true)
  }

  return (
    <div className="mx-auto max-w-md text-center">
      <PageTitle>{t('registerDone.title')}</PageTitle>
      <div className="card space-y-4 p-6 text-left">
        <p>
          <Trans i18nKey="registerDone.sent" values={{ email: email ?? t('registerDone.yourEmail') }} components={{ strong: <strong /> }} />
        </p>
        {/* Only for developers: the live site has no Mailpit. */}
        {import.meta.env.DEV && (
          <Alert kind="info">
            {t('registerDone.mailpit')}{' '}
            <a className="font-semibold underline" href="http://localhost:8025" target="_blank" rel="noreferrer">
              http://localhost:8025
            </a>
          </Alert>
        )}
        {email && (
          <button type="button" className="btn-secondary" onClick={resend} disabled={resent}>
            {resent ? t('registerDone.sentAgain') : t('registerDone.resend')}
          </button>
        )}
        <p>
          <Link to="/login" className="font-semibold text-brand-700">
            {t('registerDone.goToLogin')} →
          </Link>
        </p>
      </div>
    </div>
  )
}
