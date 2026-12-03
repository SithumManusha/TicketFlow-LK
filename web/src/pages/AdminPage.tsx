import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api, ApiError } from '../api/client'
import type { OrganizerRequest, OrganizerRequestStatus } from '../api/types'
import { StatusBadge } from '../components/StatusBadge'
import { Alert, PageTitle, Spinner } from '../components/ui'
import { formatDateTime } from '../lib/format'

/** Admin: review organizer applications (approve gives the Organizer role and emails the user). */
export function AdminPage() {
  const [status, setStatus] = useState<OrganizerRequestStatus | ''>('Pending')
  const queryClient = useQueryClient()
  const { t } = useTranslation()

  const requests = useQuery({
    queryKey: ['organizer-requests', status],
    queryFn: () => api<OrganizerRequest[]>(`/api/admin/organizer-requests${status ? `?status=${status}` : ''}`),
  })

  const refresh = () => queryClient.invalidateQueries({ queryKey: ['organizer-requests'] })

  return (
    <div>
      <PageTitle subtitle={t('admin.subtitle')}>{t('admin.title')}</PageTitle>
      <select className="input mb-4 w-48" value={status} onChange={(e) => setStatus(e.target.value as OrganizerRequestStatus | '')} aria-label={t('admin.status')}>
        <option value="Pending">{t('status.Pending')}</option>
        <option value="Approved">{t('status.Approved')}</option>
        <option value="Rejected">{t('status.Rejected')}</option>
        <option value="">{t('home.all')}</option>
      </select>

      {requests.isLoading && <Spinner />}
      {requests.data?.length === 0 && <Alert kind="info">{t('admin.nothing')}</Alert>}
      <div className="space-y-3">
        {requests.data?.map((r) => (
          <RequestRow key={r.userId} request={r} onChanged={refresh} />
        ))}
      </div>
    </div>
  )
}

function RequestRow({ request: r, onChanged }: { request: OrganizerRequest; onChanged: () => void }) {
  const [reason, setReason] = useState('')
  const { t } = useTranslation()

  const approve = useMutation({
    mutationFn: () => api(`/api/admin/organizer-requests/${r.userId}/approve`, { method: 'POST' }),
    onSuccess: onChanged,
  })
  const reject = useMutation({
    mutationFn: () => api(`/api/admin/organizer-requests/${r.userId}/reject`, { method: 'POST', body: { reason } }),
    onSuccess: onChanged,
  })
  const error = (approve.error ?? reject.error) as ApiError | null

  return (
    <div className="card space-y-2 p-4">
      <div className="flex flex-wrap items-center gap-2">
        <h2 className="font-bold">{r.orgName}</h2>
        <StatusBadge status={r.status} />
      </div>
      <p className="text-sm text-ink-muted">
        {r.fullName} · {r.email} · {r.phone} · {t('admin.applied', { time: formatDateTime(r.createdAt) })}
      </p>
      {r.rejectionReason && <p className="text-sm text-rose-700">{t('admin.reason', { reason: r.rejectionReason })}</p>}
      {error && <Alert>{error.allMessages}</Alert>}
      {r.status === 'Pending' && (
        <div className="flex flex-wrap items-center gap-2 pt-1">
          <button type="button" className="btn-primary" onClick={() => approve.mutate()} disabled={approve.isPending}>
            {t('admin.approve')}
          </button>
          <input className="input max-w-xs" placeholder={t('admin.rejectReason')} value={reason} onChange={(e) => setReason(e.target.value)} />
          <button type="button" className="btn-danger" onClick={() => reject.mutate()} disabled={!reason.trim() || reject.isPending}>
            {t('admin.reject')}
          </button>
        </div>
      )}
    </div>
  )
}
