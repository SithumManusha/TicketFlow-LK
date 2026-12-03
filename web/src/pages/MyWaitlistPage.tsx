import { useMutation, useQueryClient } from '@tanstack/react-query'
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

  return (
    <div>
      <PageTitle subtitle="When seats free up, the first person in line gets them held for 15 minutes.">My waitlist</PageTitle>
      {mine.isLoading && <Skeleton className="h-40" />}
      {mine.isError && <Alert>Couldn't load your waitlist.</Alert>}
      {mine.data?.length === 0 && (
        <EmptyState
          icon="⏳"
          title="You're not waiting for anything"
          action={
            <Link to="/" className="btn-primary">
              Browse events
            </Link>
          }
        >
          If a ticket type is sold out, press <strong>Join waitlist</strong> on the event page.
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
  const countdown = useCountdown(entry.status === 'Offered' ? entry.offerExpiresAt : null)

  const leave = useMutation({
    mutationFn: () => api(`/api/me/waitlist/${entry.id}`, { method: 'DELETE' }),
    onSuccess: () => {
      toast.show('You left the waitlist.')
      queryClient.invalidateQueries({ queryKey: ['my-waitlist'] })
    },
    onError: (e) => toast.error(e instanceof ApiError ? e.message : 'Could not leave the waitlist.'),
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
      <Badge tone={tone[entry.status]}>{entry.status}</Badge>
      {entry.status === 'Waiting' && (
        <>
          <span className="font-display text-2xl font-extrabold" aria-label={`Position ${entry.position} in line`}>
            #{entry.position}
          </span>
          <button type="button" className="btn-ghost px-3 py-1.5 text-rose-600" disabled={leave.isPending} onClick={() => leave.mutate()}>
            Leave
          </button>
        </>
      )}
      {entry.status === 'Offered' && countdown && !countdown.done && (
        <>
          <span className="font-mono text-lg font-bold tabular-nums">{countdown.text}</span>
          <Link to={`/orders/${entry.offerOrderId}/pay`} className="btn-primary">
            Pay now
          </Link>
        </>
      )}
    </li>
  )
}
