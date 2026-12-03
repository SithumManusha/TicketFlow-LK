import { useMutation } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { api, ApiError } from '../api/client'
import { Alert, Field, PageTitle } from '../components/ui'

/** Apply to become an organizer. An admin approves it; then the Organizer role appears after your next login/refresh. */
export function BecomeOrganizerPage() {
  const { t } = useTranslation()
  const [orgName, setOrgName] = useState('')
  const [phone, setPhone] = useState('')

  const apply = useMutation({
    mutationFn: () => api('/api/organizers/apply', { method: 'POST', body: { orgName, phone } }),
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    apply.mutate()
  }

  const error = apply.error instanceof ApiError ? apply.error : null

  return (
    <div className="mx-auto max-w-md">
      <PageTitle subtitle={t('becomeOrganizer.subtitle')}>{t('becomeOrganizer.title')}</PageTitle>
      {apply.isSuccess ? (
        <Alert kind="success">
          {t('becomeOrganizer.sent')}

        </Alert>
      ) : (
        <form onSubmit={submit} className="card space-y-4 p-6">
          {error && <Alert>{error.status === 409 ? t('becomeOrganizer.alreadyApplied') : error.allMessages}</Alert>}
          <Field label={t('becomeOrganizer.orgName')} required value={orgName} onChange={(e) => setOrgName(e.target.value)} error={error?.fieldError('OrgName')} />
          <Field label={t('becomeOrganizer.phone')} required placeholder="+94 77 123 4567" value={phone} onChange={(e) => setPhone(e.target.value)} error={error?.fieldError('Phone')} />
          <button type="submit" className="btn-primary w-full" disabled={apply.isPending}>
            {apply.isPending ? t('transfer.sending') : t('becomeOrganizer.apply')}
          </button>
        </form>
      )}
    </div>
  )
}
