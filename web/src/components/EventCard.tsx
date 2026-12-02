import { Link } from 'react-router'
import { API_URL } from '../api/client'
import type { EventSummary } from '../api/types'
import { formatDateTime, formatLkr } from '../lib/format'

/** One event in the list: picture, title, date, venue, cheapest price, seats left. */
export function EventCard({ event }: { event: EventSummary }) {
  return (
    <Link to={`/events/${event.id}`} className="card group flex flex-col overflow-hidden transition hover:-translate-y-0.5 hover:shadow-md">
      <EventImage imageUrl={event.imageUrl} title={event.title} />
      <div className="flex flex-1 flex-col gap-1 p-4">
        <span className="text-xs font-semibold uppercase tracking-wide text-indigo-600">{event.categoryName}</span>
        <h2 className="font-bold leading-snug text-slate-900 group-hover:text-indigo-700">{event.title}</h2>
        <p className="text-sm text-slate-600">{formatDateTime(event.startsAt)}</p>
        <p className="text-sm text-slate-600">
          {event.venue}, {event.city}
        </p>
        <div className="mt-auto flex items-center justify-between pt-3 text-sm">
          <span className="font-semibold">{event.minPriceLkr === null ? '—' : `From ${formatLkr(event.minPriceLkr)}`}</span>
          <SeatsBadge seatsLeft={event.seatsLeft} />
        </div>
      </div>
    </Link>
  )
}

export function SeatsBadge({ seatsLeft }: { seatsLeft: number }) {
  if (seatsLeft <= 0) {
    return <span className="rounded-full bg-slate-200 px-2 py-0.5 text-xs font-semibold text-slate-700">Sold out</span>
  }
  const low = seatsLeft <= 20
  return (
    <span className={`rounded-full px-2 py-0.5 text-xs font-semibold ${low ? 'bg-amber-100 text-amber-800' : 'bg-emerald-100 text-emerald-800'}`}>
      {seatsLeft} left
    </span>
  )
}

/** The event picture, or a coloured placeholder when the organizer hasn't uploaded one. */
export function EventImage({ imageUrl, title, tall = false }: { imageUrl: string | null; title: string; tall?: boolean }) {
  const height = tall ? 'h-64' : 'h-40'
  if (imageUrl) {
    return <img src={`${API_URL}${imageUrl}`} alt={title} className={`${height} w-full object-cover`} />
  }
  return (
    <div className={`${height} flex w-full items-center justify-center bg-gradient-to-br from-indigo-500 via-violet-500 to-amber-400 p-4`}>
      <span className="line-clamp-2 text-center text-lg font-extrabold text-white/90">{title}</span>
    </div>
  )
}
