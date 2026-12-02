import { useMutation, useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link, useLocation, useNavigate, useParams } from 'react-router'
import { api, ApiError } from '../api/client'
import type { EventDetail, Order } from '../api/types'
import { useAuth } from '../auth/useAuth'
import { EventImage, SeatsBadge } from '../components/EventCard'
import { LiveDot } from '../components/LiveDot'
import { useLiveSeats } from '../components/useLive'
import { Alert, Spinner } from '../components/Ui'
import { formatDateTime, formatLkr } from '../lib/format'

const MAX_PER_ORDER = 10

/** One event: details, ticket types with quantity pickers, and the Reserve button. */
export function EventDetailPage() {
  const { id } = useParams()
  const { user } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()

  // How many of each ticket type the buyer wants: { ticketTypeId: quantity }.
  const [quantities, setQuantities] = useState<Record<string, number>>({})

  const event = useQuery({
    queryKey: ['event', id],
    queryFn: () => api<EventDetail>(`/api/events/${id}`, { auth: false }),
  })

  // Seats left update by themselves while this page is open (SignalR).
  const live = useLiveSeats(id)

  const reserve = useMutation({
    mutationFn: () =>
      api<Order>('/api/orders', {
        method: 'POST',
        // Only ids and quantities: the server decides the prices.
        body: {
          items: Object.entries(quantities)
            .filter(([, q]) => q > 0)
            .map(([ticketTypeId, quantity]) => ({ ticketTypeId, quantity })),
        },
      }),
    onSuccess: (order) => navigate(`/orders/${order.id}/pay`),
  })

  if (event.isLoading) return <Spinner />
  if (event.isError || !event.data) {
    return <Alert>{event.error instanceof ApiError && event.error.status === 404 ? 'Event not found.' : "Couldn't load this event."}</Alert>
  }

  const e = event.data
  const totalTickets = Object.values(quantities).reduce((sum, q) => sum + q, 0)
  const totalPrice = e.ticketTypes.reduce((sum, t) => sum + (quantities[t.id] ?? 0) * t.priceLkr, 0)
  const seatsLeft = e.ticketTypes.reduce((sum, t) => sum + t.available, 0)

  const setQuantity = (ticketTypeId: string, quantity: number) =>
    setQuantities((current) => ({ ...current, [ticketTypeId]: quantity }))

  return (
    <div className="grid gap-8 lg:grid-cols-3">
      <div className="lg:col-span-2">
        <div className="card overflow-hidden">
          <EventImage imageUrl={e.imageUrl} title={e.title} tall />
          <div className="space-y-3 p-6">
            <span className="text-xs font-semibold uppercase tracking-wide text-indigo-600">{e.categoryName}</span>
            <h1 className="text-3xl font-bold tracking-tight">{e.title}</h1>
            <p className="text-slate-700">
              <strong>{formatDateTime(e.startsAt)}</strong> – {formatDateTime(e.endsAt)}
            </p>
            <p className="text-slate-700">
              {e.venue}, {e.city}
            </p>
            <p className="whitespace-pre-line pt-2 text-slate-700">{e.description}</p>
          </div>
        </div>
      </div>

      <aside className="card h-fit space-y-4 p-6">
        <div className="flex items-center justify-between">
          <h2 className="flex items-center gap-2 text-lg font-bold">
            Tickets <LiveDot live={live} />
          </h2>
          <SeatsBadge seatsLeft={seatsLeft} />
        </div>

        {e.ticketTypes.map((t) => {
          const max = Math.min(t.available, MAX_PER_ORDER)
          return (
            <div key={t.id} className="flex items-center justify-between gap-3 border-t border-slate-100 pt-3">
              <div>
                <p className="font-semibold">{t.name}</p>
                <p className="text-sm text-slate-600">{formatLkr(t.priceLkr)}</p>
                <p className="text-xs text-slate-500">{t.available > 0 ? `${t.available} left` : 'Sold out'}</p>
              </div>
              <select
                className="input w-20"
                aria-label={`Quantity of ${t.name}`}
                disabled={max === 0}
                value={quantities[t.id] ?? 0}
                onChange={(ev) => setQuantity(t.id, Number(ev.target.value))}
              >
                {Array.from({ length: max + 1 }, (_, n) => (
                  <option key={n} value={n}>
                    {n}
                  </option>
                ))}
              </select>
            </div>
          )
        })}

        <div className="flex items-center justify-between border-t border-slate-200 pt-3 font-semibold">
          <span>Total</span>
          <span>{formatLkr(totalPrice)}</span>
        </div>

        {totalTickets > MAX_PER_ORDER && <Alert>You can buy at most {MAX_PER_ORDER} tickets per order.</Alert>}
        {reserve.isError && <Alert>{reserve.error instanceof ApiError ? reserve.error.allMessages : 'Something went wrong.'}</Alert>}

        {user ? (
          <button
            type="button"
            className="btn-primary w-full"
            disabled={totalTickets === 0 || totalTickets > MAX_PER_ORDER || reserve.isPending}
            onClick={() => reserve.mutate()}
          >
            {reserve.isPending ? 'Reserving…' : `Reserve ${totalTickets || ''} ticket${totalTickets === 1 ? '' : 's'}`}
          </button>
        ) : (
          <Link to="/login" state={{ from: location.pathname }} className="btn-primary w-full">
            Log in to buy tickets
          </Link>
        )}
        <p className="text-xs text-slate-500">Seats are held for you for 10 minutes while you pay.</p>
      </aside>
    </div>
  )
}
