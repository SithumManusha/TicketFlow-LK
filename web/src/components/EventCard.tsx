import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { API_URL } from '../api/client'
import type { EventSummary } from '../api/types'
import { eventColors } from '../lib/eventColors'
import { dateParts, formatDateTime, formatLkr, formatNumber } from '../lib/format'
import { Badge, Skeleton } from './ui'

/** One event in the list: cover picture, date block, title, city, cheapest price, seats left. */
export function EventCard({ event }: { event: EventSummary }) {
  const { t } = useTranslation()
  const date = dateParts(event.startsAt)
  return (
    <Link
      to={`/events/${event.id}`}
      className="card group flex flex-col overflow-hidden transition duration-200 hover:-translate-y-1 hover:shadow-xl hover:shadow-brand-900/10"
    >
      <div className="relative">
        <EventImage imageUrl={event.imageUrl} title={event.title} colorKey={event.id} />
        <span className="absolute left-3 top-3 rounded-full bg-black/45 px-2.5 py-1 text-xs font-semibold text-white backdrop-blur">
          {event.categoryName}
        </span>
        <div className="absolute right-3 top-3">
          <SeatsBadge seatsLeft={event.seatsLeft} capacity={event.capacity} />
        </div>
      </div>
      <div className="flex flex-1 gap-4 p-4">
        <div aria-hidden className="flex h-14 w-12 shrink-0 flex-col items-center justify-center rounded-xl bg-brand-600/10 text-brand-700 dark:text-brand-300">
          <span className="text-[10px] font-bold tracking-wider">{date.month}</span>
          <span className="font-display text-xl font-extrabold leading-none">{date.day}</span>
        </div>
        <div className="flex min-w-0 flex-1 flex-col">
          <h2 className="font-display text-lg font-bold leading-snug text-ink group-hover:text-brand-700 dark:group-hover:text-brand-300">{event.title}</h2>
          <p className="mt-0.5 text-sm text-ink-muted">
            <span className="sr-only">{formatDateTime(event.startsAt)}, </span>
            {date.weekday} {date.time} · {t(`cities.${event.city}`, { defaultValue: event.city })}
          </p>
          <p className="truncate text-sm text-ink-subtle">{event.venue}</p>
          <p className="mt-auto pt-3 text-sm text-ink-muted">
            {event.minPriceLkr === null ? (
              t('events.noTicketsYet')
            ) : (
              <>
                {t('events.from')} <span className="font-display text-base font-bold text-ink">{formatLkr(event.minPriceLkr)}</span>
              </>
            )}
          </p>
        </div>
      </div>
    </Link>
  )
}

/** Loading placeholder with the same shape as an EventCard. */
export function EventCardSkeleton() {
  return (
    <div className="card overflow-hidden">
      <Skeleton className="aspect-[16/9] rounded-none" />
      <div className="flex gap-4 p-4">
        <Skeleton className="h-14 w-12 rounded-xl" />
        <div className="flex-1 space-y-2">
          <Skeleton className="h-5 w-3/4" />
          <Skeleton className="h-4 w-1/2" />
          <Skeleton className="h-4 w-1/3" />
        </div>
      </div>
    </div>
  )
}

/** "12 left" — turns red when fewer than 10% of all seats remain. */
export function SeatsBadge({ seatsLeft, capacity }: { seatsLeft: number; capacity?: number }) {
  const { t } = useTranslation()
  if (seatsLeft <= 0) return <Badge tone="neutral">{t('events.soldOut')}</Badge>
  const almostGone = capacity ? seatsLeft < capacity * 0.1 : seatsLeft <= 20
  return (
    <span
      className={`inline-flex items-center rounded-full px-2.5 py-1 text-xs font-bold shadow-sm ${
        almostGone ? 'bg-rose-600 text-white' : 'bg-white/90 text-ink dark:bg-black/60 dark:text-white'
      }`}
    >
      {almostGone ? t('events.onlyLeft', { count: seatsLeft }) : t('events.left', { count: seatsLeft, formatted: formatNumber(seatsLeft) })}
    </span>
  )
}

/** The event picture, or an on-brand gradient when the organizer hasn't uploaded one. */
export function EventImage({ imageUrl, title, colorKey, tall = false }: { imageUrl: string | null; title: string; colorKey?: string; tall?: boolean }) {
  const { t } = useTranslation()
  const shape = tall ? 'aspect-[16/9] md:aspect-[21/9]' : 'aspect-[16/9]'
  if (imageUrl) {
    return (
      <img
        src={`${API_URL}${imageUrl}`}
        alt={t('events.coverImageFor', { title })}
        loading="lazy"
        className={`${shape} w-full object-cover transition duration-500 group-hover:scale-[1.03]`}
      />
    )
  }
  return (
    <div role="img" aria-label={t('events.coverFor', { title })} className={`${shape} flex w-full items-end p-5`} style={{ background: eventColors(colorKey ?? title).gradient }}>
      <span className="line-clamp-2 font-display text-2xl font-extrabold text-white/90">{title}</span>
    </div>
  )
}
