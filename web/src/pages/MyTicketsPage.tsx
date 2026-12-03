import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router'
import { api } from '../api/client'
import type { MyTicket } from '../api/types'
import { Alert, EmptyState, PageTitle, Skeleton } from '../components/ui'
import { TransferButton } from '../components/TransferTicketModal'
import { WalletTicket } from '../components/WalletTicket'

const HINT_KEY = 'ticketflow.a2hs-hint-dismissed'

/** All my tickets as wallet-style passes (show the QR at the gate). */
export function MyTicketsPage() {
  const tickets = useQuery({ queryKey: ['my-tickets'], queryFn: () => api<MyTicket[]>('/api/me/tickets') })

  const upcoming = tickets.data?.filter((t) => t.status === 'Valid') ?? []
  const past = tickets.data?.filter((t) => t.status !== 'Valid') ?? []

  return (
    <div>
      <PageTitle subtitle="Show the QR code at the entrance. Each code works once.">My tickets</PageTitle>
      <AddToHomeHint />

      {tickets.isLoading && (
        <div className="grid gap-8 md:grid-cols-2 lg:grid-cols-3">
          {[0, 1, 2].map((i) => (
            <Skeleton key={i} className="mx-auto h-[540px] w-full max-w-sm rounded-3xl" />
          ))}
        </div>
      )}
      {tickets.isError && <Alert>Couldn't load your tickets.</Alert>}
      {tickets.data?.length === 0 && (
        <EmptyState
          title="No tickets yet"
          action={
            <Link to="/" className="btn-primary">
              Browse events
            </Link>
          }
        >
          When you buy tickets they appear here as passes with QR codes, ready for the gate.
        </EmptyState>
      )}

      {upcoming.length > 0 && (
        <div className="grid gap-8 md:grid-cols-2 lg:grid-cols-3">
          {upcoming.map((t) => (
            <WalletTicket key={t.id} ticket={t} actions={<TransferButton ticket={t} />} />
          ))}
        </div>
      )}

      {past.length > 0 && (
        <section className="mt-12">
          <h2 className="mb-4 text-xl font-bold text-ink-muted">Used & past tickets</h2>
          <div className="grid gap-8 md:grid-cols-2 lg:grid-cols-3">
            {past.map((t) => (
              <WalletTicket key={t.id} ticket={t} />
            ))}
          </div>
        </section>
      )}
    </div>
  )
}

/** A one-time tip: add the app to the home screen so tickets open even with bad signal at the venue. */
function AddToHomeHint() {
  const standalone = window.matchMedia('(display-mode: standalone)').matches
  const [dismissed, setDismissed] = useState(() => standalone || localStorage.getItem(HINT_KEY) === '1')
  if (dismissed) return null
  return (
    <div className="mb-6 flex items-start gap-3 rounded-2xl border border-saffron-400/40 bg-saffron-400/10 p-4 text-sm">
      <span aria-hidden className="text-2xl">
        📲
      </span>
      <p className="flex-1 text-ink">
        <strong>Tip:</strong> add TicketFlow to your home screen (browser menu → <em>Add to Home screen</em> / <em>Install app</em>) so your tickets are one tap
        away at the gate.
      </p>
      <button
        type="button"
        className="btn-ghost px-2 py-1"
        aria-label="Dismiss tip"
        onClick={() => {
          localStorage.setItem(HINT_KEY, '1')
          setDismissed(true)
        }}
      >
        ✕
      </button>
    </div>
  )
}
