import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { api, ApiError } from '../api/client'
import type { WaitlistEntry } from '../api/types'
import { useAuth } from '../auth/useAuth'
import { createHub } from '../lib/realtime'
import { useToast } from './ui/toast'
import { useCountdown, useMyWaitlist } from './useWaitlist'

/**
 * Shown on a SOLD-OUT ticket type: "Join waitlist" (pick 1-4), or my place in line
 * if I'm already waiting.
 */
export function JoinWaitlist({ eventId, ticketTypeId, ticketTypeName }: { eventId: string; ticketTypeId: string; ticketTypeName: string }) {
  const queryClient = useQueryClient()
  const toast = useToast()
  const mine = useMyWaitlist()
  const [quantity, setQuantity] = useState(1)

  const join = useMutation({
    mutationFn: () => api<WaitlistEntry>(`/api/events/${eventId}/waitlist`, { method: 'POST', body: { ticketTypeId, quantity } }),
    onSuccess: (entry) => {
      toast.success(`You're #${entry.position} in line for ${ticketTypeName}. We'll email you if seats free up.`)
      queryClient.invalidateQueries({ queryKey: ['my-waitlist'] })
    },
    onError: (e) => toast.error(e instanceof ApiError ? e.message : 'Could not join the waitlist.'),
  })

  const entry = mine.data?.find((w) => w.ticketTypeId === ticketTypeId && (w.status === 'Waiting' || w.status === 'Offered'))
  if (entry?.status === 'Waiting') {
    return (
      <Link to="/my/waitlist" className="rounded-lg bg-saffron-400/15 px-2.5 py-1.5 text-xs font-bold text-saffron-700 dark:text-saffron-300">
        #{entry.position} in line
      </Link>
    )
  }
  if (entry?.status === 'Offered') {
    return (
      <Link to={`/orders/${entry.offerOrderId}/pay`} className="btn-primary px-3 py-1.5 text-xs">
        Pay now
      </Link>
    )
  }

  return (
    <div className="flex items-center gap-1.5">
      <label className="sr-only" htmlFor={`wl-${ticketTypeId}`}>
        Tickets wanted for {ticketTypeName}
      </label>
      <select id={`wl-${ticketTypeId}`} className="input h-9 w-14 px-2 py-0 text-sm" value={quantity} onChange={(e) => setQuantity(Number(e.target.value))}>
        {[1, 2, 3, 4].map((n) => (
          <option key={n}>{n}</option>
        ))}
      </select>
      <button type="button" className="btn-secondary h-9 whitespace-nowrap px-3 text-xs" disabled={join.isPending} onClick={() => join.mutate()}>
        {join.isPending ? 'Joining…' : 'Join waitlist'}
      </button>
    </div>
  )
}

/**
 * The banner at the top of every page when seats from the waitlist are held for me:
 * countdown + Pay button. It also listens on the private notifications hub, so the
 * banner appears the moment the server makes the offer (no refresh needed).
 */
export function WaitlistOfferBanner() {
  const { user } = useAuth()
  const queryClient = useQueryClient()
  const toast = useToast()
  const mine = useMyWaitlist()

  useEffect(() => {
    if (!user) return
    const hub = createHub('/hubs/notifications', true)
    hub.on('WaitlistOffer', () => {
      toast.success('Seats from the waitlist are held for you!')
      queryClient.invalidateQueries({ queryKey: ['my-waitlist'] })
    })
    hub.start().catch(() => undefined) // optional: polling still finds the offer
    return () => void hub.stop()
  }, [user, queryClient, toast])

  const offers = mine.data?.filter((w) => w.status === 'Offered') ?? []
  if (offers.length === 0) return null
  return (
    <div className="space-y-2" role="status">
      {offers.map((o) => (
        <OfferRow key={o.id} entry={o} />
      ))}
    </div>
  )
}

function OfferRow({ entry }: { entry: WaitlistEntry }) {
  const countdown = useCountdown(entry.offerExpiresAt)
  if (countdown?.done) return null
  return (
    <div className="mb-6 flex flex-wrap items-center gap-3 rounded-2xl border border-brand-500/40 bg-brand-600/10 p-4">
      <span aria-hidden className="text-2xl">
        🎉
      </span>
      <p className="flex-1 text-sm text-ink">
        <strong>Your waitlist seats are ready:</strong> {entry.quantity} × {entry.ticketTypeName} for <strong>{entry.eventTitle}</strong>. Pay within{' '}
        <span className="font-mono font-bold tabular-nums">{countdown?.text}</span> or they go to the next person.
      </p>
      <Link to={`/orders/${entry.offerOrderId}/pay`} className="btn-primary whitespace-nowrap">
        Pay now
      </Link>
    </div>
  )
}
