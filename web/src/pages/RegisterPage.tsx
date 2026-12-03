import { useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router'
import { ApiError } from '../api/client'
import { useAuth } from '../auth/useAuth'
import { Alert, Field, PageTitle } from '../components/ui'

export function RegisterPage() {
  const { register } = useAuth()
  const { t } = useTranslation()
  const navigate = useNavigate()

  const [fullName, setFullName] = useState('')
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<ApiError | null>(null)
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await register(email, password, fullName)
      navigate('/register/done', { state: { email } })
    } catch (err) {
      setError(err instanceof ApiError ? err : new ApiError(0, { detail: t('common.serverUnreachable') }))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="mx-auto max-w-md">
      <PageTitle subtitle={t('register.subtitle')}>{t('register.title')}</PageTitle>
      <form onSubmit={submit} className="card space-y-4 p-6">
        {/* Identity errors (weak password, email taken) come back as one list. */}
        {error && <Alert>{error.allMessages}</Alert>}
        <Field label={t('form.fullName')} required value={fullName} onChange={(e) => setFullName(e.target.value)} />
        <Field label={t('form.email')} type="email" autoComplete="email" required value={email} onChange={(e) => setEmail(e.target.value)} />
        <Field
          label={t('form.password')}
          type="password"
          autoComplete="new-password"
          required
          minLength={8}
          value={password}
          onChange={(e) => setPassword(e.target.value)}
        />
        <p className="text-xs text-ink-subtle">{t('register.passwordRules')}</p>
        <button type="submit" className="btn-primary w-full" disabled={busy}>
          {busy ? t('register.busy') : t('nav.signUp')}
        </button>
        <p className="text-center text-sm text-ink-muted">
          {t('register.already')}{' '}
          <Link to="/login" className="font-semibold text-brand-700">
            {t('nav.logIn')}
          </Link>
        </p>
      </form>
    </div>
  )
}
