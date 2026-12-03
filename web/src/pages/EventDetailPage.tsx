import { useMutation, useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link, useLocation, useNavigate, useParams } from 'react-router'
import { api, ApiError } from '../api/client'
import type { EventDetail, Order } from '../api/types'
import { useAuth } from '../auth/useAuth'
import { EventImage, SeatsBadge } from '../components/EventCard'
import { LiveDot } from '../components/LiveDot'
import { useLiveSeats } from '../components/useLive'
import { JoinWaitlist } from '../components/Waitlist'
import { Alert, Skeleton } from '../components/ui'
import { useToast } from '../components/ui/toast'
import { dateParts, formatDateTime, formatLkr } from '../lib/format'

const MAX_PER_ORDER = 10

/** One event: big cover, details, and a sticky panel with ticket pickers + Reserve. */
export function EventDetailPage() {
  const { id } = useParams()
  const { user } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()
  const toast = useToast()

  // How many of each ticket type the buyer wants: { ticketTypeId: quantity }.
  const [quantities, setQuantities] = useState<Record<string, number>>({})
  // Optional promo code; the server checks it and calculates the discount.
  const [promoCode, setPromoCode] = useState('')
  const [showPromo, setShowPromo] = useState(false)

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
          promoCode: promoCode.trim() || null,
        },
      }),
    onSuccess: (order) => {
      toast.success('Seats held for 10 minutes. Complete payment to confirm.')
      navigate(`/orders/${order.id}/pay`)
    },
    onError: () => toast.error('Could not reserve those seats.'),
  })

  if (event.isLoading) return <DetailSkeleton />
  if (event.isError || !event.data) {
    return <Alert>{event.error instanceof ApiError && event.error.status === 404 ? 'Event not found.' : "Couldn't load this event."}</Alert>
  }

  const e = event.data
  const totalTickets = Object.values(quantities).reduce((sum, q) => sum + q, 0)
  const totalPrice = e.ticketTypes.reduce((sum, t) => sum + (quantities[t.id] ?? 0) * t.priceLkr, 0)
  const seatsLeft = e.ticketTypes.reduce((sum, t) => sum + t.available, 0)
  const capacity = e.ticketTypes.reduce((sum, t) => sum + t.capacity, 0)
  const d = dateParts(e.startsAt)

  const setQuantity = (ticketTypeId: string, quantity: number) => setQuantities((current) => ({ ...current, [ticketTypeId]: quantity }))

  return (
    <div>
      <div className="relative -mx-4 overflow-hidden sm:mx-0 sm:rounded-3xl">
        <EventImage imageUrl={e.imageUrl} title={e.title} colorKey={e.id} tall />
        <div className="absolute inset-0 bg-gradient-to-t from-black/80 via-black/20 to-transparent" />
        <div className="absolute inset-x-0 bottom-0 p-5 text-white sm:p-8">
          <span className="rounded-full bg-white/20 px-3 py-1 text-xs font-semibold backdrop-blur">{e.categoryName}</span>
          <h1 className="mt-3 max-w-3xl font-display text-3xl font-extrabold leading-tight sm:text-5xl">{e.title}</h1>
        </div>
      </div>

      <div className="mt-8 grid gap-8 lg:grid-cols-3">
        <div className="space-y-6 lg:col-span-2">
          <dl className="grid gap-4 sm:grid-cols-2">
            <InfoTile icon="📅" label="When">
              {d.weekday} {d.day} {d.month}, {d.time}
              <span className="block text-sm font-normal text-ink-subtle">until {formatDateTime(e.endsAt)}</span>
            </InfoTile>
            <InfoTile icon="📍" label="Where">
              {e.venue}
              <span className="block text-sm font-normal text-ink-subtle">{e.city}</span>
            </InfoTile>
          </dl>
          <section className="card p-6">
            <h2 className="mb-3 text-xl font-bold">About this event</h2>
            <p className="whitespace-pre-line leading-relaxed text-ink-muted">{e.description}</p>
          </section>
        </div>

        {/* Sticky purchase panel: stays in view while scrolling on desktop. */}
        <aside aria-label="Buy tickets" className="card h-fit space-y-4 p-6 lg:sticky lg:top-24">
          <div className="flex items-center justify-between">
            <h2 className="flex items-center gap-2 text-xl font-bold">
              Tickets <LiveDot live={live} />
            </h2>
            <SeatsBadge seatsLeft={seatsLeft} capacity={capacity} />
          </div>

          <ul className="space-y-2">
            {e.ticketTypes.map((t) => {
              const max = Math.min(t.available, MAX_PER_ORDER)
              const qty = quantities[t.id] ?? 0
              return (
                <li key={t.id} className={`flex items-center justify-between gap-3 rounded-xl border p-3 transition ${qty > 0 ? 'border-brand-500 bg-brand-600/5' : 'border-line'}`}>
                  <div>
                    <p className="font-semibold">{t.name}</p>
                    <p className="font-display text-lg font-bold">{formatLkr(t.priceLkr)}</p>
                    <p className={`text-xs ${t.available > 0 && t.available < t.capacity * 0.1 ? 'font-semibold text-rose-600 dark:text-rose-400' : 'text-ink-subtle'}`}>
                      {t.available > 0 ? `${t.available} left` : 'Sold out'}
                    </p>
                  </div>
                  {/* Sold out + logged in: offer the waitlist instead of the quantity picker. */}
                  {t.available === 0 && user ? (
                    <JoinWaitlist eventId={e.id} ticketTypeId={t.id} ticketTypeName={t.name} />
                  ) : (
                    <Stepper label={t.name} value={qty} max={max} onChange={(q) => setQuantity(t.id, q)} />
                  )}
                </li>
              )
            })}
          </ul>

          <div className="flex items-baseline justify-between border-t border-line pt-4">
            <span className="text-ink-muted">Total</span>
            <span className="font-display text-2xl font-extrabold">{formatLkr(totalPrice)}</span>
          </div>

          {showPromo ? (
            <div>
              <label htmlFor="promo" className="mb-1.5 block text-sm font-medium">
                Promo code
              </label>
              <input
                id="promo"
                className="input font-mono uppercase"
                placeholder="e.g. VESAK25"
                value={promoCode}
                maxLength={30}
                onChange={(ev) => setPromoCode(ev.target.value)}
              />
              <p className="mt-1 text-xs text-ink-subtle">The discount is applied when you reserve.</p>
            </div>
          ) : (
            <button type="button" className="text-sm font-semibold text-brand-700 hover:underline dark:text-brand-300" onClick={() => setShowPromo(true)}>
              Have a promo code?
            </button>
          )}

          {totalTickets > MAX_PER_ORDER && <Alert>You can buy at most {MAX_PER_ORDER} tickets per order.</Alert>}
          {reserve.isError && <Alert>{reserve.error instanceof ApiError ? reserve.error.allMessages : 'Something went wrong.'}</Alert>}

          {user ? (
            <button
              type="button"
              className="btn-primary w-full py-3 text-base"
              disabled={totalTickets === 0 || totalTickets > MAX_PER_ORDER || reserve.isPending}
              onClick={() => reserve.mutate()}
            >
              {reserve.isPending ? 'Reserving…' : totalTickets ? `Reserve ${totalTickets} ticket${totalTickets === 1 ? '' : 's'}` : 'Choose tickets'}
            </button>
          ) : (
            <Link to="/login" state={{ from: location.pathname }} className="btn-primary w-full py-3 text-base">
              Log in to buy tickets
            </Link>
          )}
          <p className="text-center text-xs text-ink-subtle">🔒 Seats are held for you for 10 minutes while you pay.</p>
        </aside>
      </div>
    </div>
  )
}

function InfoTile({ icon, label, children }: { icon: string; label: string; children: React.ReactNode }) {
  return (
    <div className="card flex gap-4 p-4">
      <span aria-hidden className="flex h-11 w-11 shrink-0 items-center justify-center rounded-xl bg-saffron-400/15 text-xl">
        {icon}
      </span>
      <div>
        <dt className="text-xs font-semibold uppercase tracking-wider text-ink-subtle">{label}</dt>
        <dd className="font-semibold text-ink">{children}</dd>
      </div>
    </div>
  )
}

/** − 2 + quantity picker (big touch targets, keyboard friendly). */
function Stepper({ label, value, max, onChange }: { label: string; value: number; max: number; onChange: (v: number) => void }) {
  return (
    <div className="flex items-center gap-1" role="group" aria-label={`Quantity of ${label}`}>
      <button type="button" className="btn-secondary h-9 w-9 p-0" aria-label={`Fewer ${label}`} disabled={value <= 0} onClick={() => onChange(value - 1)}>
        −
      </button>
      <output aria-live="polite" className="w-7 text-center font-bold">
        {value}
      </output>
      <button type="button" className="btn-secondary h-9 w-9 p-0" aria-label={`More ${label}`} disabled={value >= max} onClick={() => onChange(value + 1)}>
        +
      </button>
    </div>
  )
}

function DetailSkeleton() {
  return (
    <div aria-busy="true" aria-label="Loading event">
      <Skeleton className="aspect-[16/9] w-full rounded-3xl md:aspect-[21/9]" />
      <div className="mt-8 grid gap-8 lg:grid-cols-3">
        <div className="space-y-4 lg:col-span-2">
          <Skeleton className="h-20" />
          <Skeleton className="h-40" />
        </div>
        <Skeleton className="h-72" />
      </div>
    </div>
  )
}
