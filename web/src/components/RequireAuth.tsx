import type { ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { Navigate, useLocation } from 'react-router'
import type { Role } from '../api/types'
import { useAuth } from '../auth/useAuth'

/**
 * Shows the page only to logged-in users (and, optionally, only to some roles).
 * Not logged in -> go to /login and come back here afterwards.
 * Remember: this only hides pages. The API checks permissions on every request.
 */
export function RequireAuth({ children, roles }: { children: ReactNode; roles?: Role[] }) {
  const { user, loading, hasRole } = useAuth()
  const location = useLocation()
  const { t } = useTranslation()

  if (loading) {
    return <p className="p-8 text-center text-ink-subtle">{t('common.loading')}</p>
  }

  if (!user) {
    return <Navigate to="/login" replace state={{ from: location.pathname + location.search }} />
  }

  if (roles && !hasRole(...roles)) {
    return (
      <div className="mx-auto max-w-lg p-8 text-center">
        <h1 className="text-xl font-bold">{t('auth.notAllowed')}</h1>
        <p className="mt-2 text-ink-muted">{t('auth.needsRole', { roles: roles.map((r) => t(`roles.${r}`)).join(' / ') })}</p>
      </div>
    )
  }

  return <>{children}</>
}
