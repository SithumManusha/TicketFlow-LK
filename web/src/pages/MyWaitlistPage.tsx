import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Trans, useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { api, ApiError } from '../api/client'
import type { WaitlistEntry, WaitlistStatus } from '../api/types'
import { useCountdown, useMyWaitlist } from '../components/useWaitlist'
import { Alert, Badge, EmptyState, PageTitle, Skeleton } from '../components/ui'
import { useToast } from '../components/ui/toast'
import { formatDateTime } from '../lib/format'

const tone: Record<WaitlistStatus, 'brand' | 'success' | 'warning' | 'neutral' | 'danger'> = {
  Waiting: 'warning',
  Offered: 'brand',
  Accepted: 'success',
  Expired: 'neutral',
  Cancelled: 'neutral',
}

/** "My waitlist": my place in each line, open offers with a countdown, and Leave. */
export function MyWaitlistPage() {
  const mine = useMyWaitlist()
  const { t } = useTranslation()

  return (
    <div>
      <PageTitle subtitle={t('waitlist.subtitle')}>{t('waitlist.title')}</PageTitle>
      {mine.isLoading && <Skeleton className="h-40" />}
      {mine.isError && <Alert>{t('waitlist.loadFailed')}</Alert>}
      {mine.data?.length === 0 && (
        <EmptyState
          icon="⏳"
          title={t('waitlist.emptyTitle')}
          action={
            <Link to="/" className="btn-primary">
              {t('common.browseEvents')}
            </Link>
          }
        >
          <Trans i18nKey="waitlist.emptyText" components={{ strong: <strong /> }} />
        </EmptyState>
      )}
      <ul className="space-y-3">
        {mine.data?.map((w) => (
          <WaitlistRow key={w.id} entry={w} />
        ))}
      </ul>
    </div>
  )
}

function WaitlistRow({ entry }: { entry: WaitlistEntry }) {
  const queryClient = useQueryClient()
  const toast = useToast()
  const { t } = useTranslation()
  const countdown = useCountdown(entry.status === 'Offered' ? entry.offerExpiresAt : null)

  const leave = useMutation({
    mutationFn: () => api(`/api/me/waitlist/${entry.id}`, { method: 'DELETE' }),
    onSuccess: () => {
      toast.show(t('waitlist.left'))
      queryClient.invalidateQueries({ queryKey: ['my-waitlist'] })
    },
    onError: (e) => toast.error(e instanceof ApiError ? e.message : t('waitlist.leaveFailed')),
  })

  return (
    <li className="card flex flex-wrap items-center gap-4 p-4">
      <div className="min-w-0 flex-1">
        <Link to={`/events/${entry.eventId}`} className="font-bold hover:underline">
          {entry.eventTitle}
        </Link>
        <p className="text-sm text-ink-muted">
          {entry.quantity} × {entry.ticketTypeName} · {formatDateTime(entry.eventStartsAt)}
        </p>
      </div>
      <Badge tone={tone[entry.status]}>{t(`status.${entry.status}`)}</Badge>
      {entry.status === 'Waiting' && (
        <>
          <span className="font-display text-2xl font-extrabold" aria-label={t('waitlist.positionLabel', { position: entry.position })}>
            #{entry.position}
          </span>
          <button type="button" className="btn-ghost px-3 py-1.5 text-rose-600" disabled={leave.isPending} onClick={() => leave.mutate()}>
            {t('waitlist.leave')}
          </button>
        </>
      )}
      {entry.status === 'Offered' && countdown && !countdown.done && (
        <>
          <span className="font-mono text-lg font-bold tabular-nums">{countdown.text}</span>
          <Link to={`/orders/${entry.offerOrderId}/pay`} className="btn-primary">
            {t('waitlist.payNow')}
          </Link>
        </>
      )}
    </li>
  )
}
