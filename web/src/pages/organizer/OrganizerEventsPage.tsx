import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { api } from '../../api/client'
import type { EventSummary } from '../../api/types'
import { StatusBadge } from '../../components/StatusBadge'
import { Alert, PageTitle, Spinner } from '../../components/ui'
import { formatDateTime, formatLkr } from '../../lib/format'

/** Organizer dashboard: all my events (drafts too). */
export function OrganizerEventsPage() {
  const { t } = useTranslation()
  const events = useQuery({ queryKey: ['organizer-events'], queryFn: () => api<EventSummary[]>('/api/organizer/events') })

  return (
    <div>
      <div className="flex flex-wrap items-start justify-between gap-3">
        <PageTitle subtitle={t('organizer.subtitle')}>{t('organizer.myEvents')}</PageTitle>
        <Link to="/organizer/events/new" className="btn-primary">
          + {t('organizer.newEvent')}
        </Link>
      </div>

      {events.isLoading && <Spinner />}
      {events.data?.length === 0 && <Alert kind="info">{t('organizer.noEvents')}</Alert>}

      <div className="card divide-y divide-line">
        {events.data?.map((e) => (
          <Link key={e.id} to={`/organizer/events/${e.id}`} className="flex flex-wrap items-center justify-between gap-3 p-4 hover:bg-surface-muted">
            <div>
              <div className="flex items-center gap-2">
                <span className="font-semibold">{e.title}</span>
                <StatusBadge status={e.status} />
              </div>
              <p className="text-sm text-ink-muted">
                {formatDateTime(e.startsAt)} · {e.venue}, {e.city}
              </p>
            </div>
            <div className="text-right text-sm text-ink-muted">
              <p>{e.minPriceLkr === null ? t('organizer.noTicketTypes') : `${t('events.from')} ${formatLkr(e.minPriceLkr)}`}</p>
              <p>{t('organizer.seatsLeft', { count: e.seatsLeft })}</p>
            </div>
          </Link>
        ))}
      </div>
    </div>
  )
}
