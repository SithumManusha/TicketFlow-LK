import { useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation, useNavigate } from 'react-router'
import { ApiError } from '../api/client'
import { useAuth } from '../auth/useAuth'
import { Alert, Field, PageTitle } from '../components/ui'

export function LoginPage() {
  const { login } = useAuth()
  const { t } = useTranslation()
  const navigate = useNavigate()
  const location = useLocation()
  const from = (location.state as { from?: string } | null)?.from ?? '/'

  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await login(email, password)
      navigate(from, { replace: true }) // back to the page that sent us here
    } catch (err) {
      // 401 = wrong email/password, 403 = email not confirmed yet.
      setError(err instanceof ApiError ? err.message : t('common.serverUnreachable'))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="mx-auto max-w-md">
      <PageTitle subtitle={t('login.subtitle')}>{t('nav.logIn')}</PageTitle>
      <form onSubmit={submit} className="card space-y-4 p-6">
        {error && <Alert>{error}</Alert>}
        <Field label={t('form.email')} type="email" autoComplete="email" required value={email} onChange={(e) => setEmail(e.target.value)} />
        <Field
          label={t('form.password')}
          type="password"
          autoComplete="current-password"
          required
          value={password}
          onChange={(e) => setPassword(e.target.value)}
        />
        <button type="submit" className="btn-primary w-full" disabled={busy}>
          {busy ? t('login.busy') : t('nav.logIn')}
        </button>
        <p className="text-center text-sm text-ink-muted">
          {t('login.newHere')}{' '}
          <Link to="/register" className="font-semibold text-brand-700">
            {t('login.createAccount')}
          </Link>
        </p>
      </form>
    </div>
  )
}
