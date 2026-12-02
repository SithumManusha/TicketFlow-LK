import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { api } from '../api/client'
import type { MyTicket } from '../api/types'
import { StatusBadge } from '../components/StatusBadge'
import { TicketQr } from '../components/TicketQr'
import { Alert, PageTitle, Spinner } from '../components/Ui'
import { formatDateTime } from '../lib/format'

/** All my tickets with their QR codes (show the QR at the gate). */
export function MyTicketsPage() {
  const tickets = useQuery({ queryKey: ['my-tickets'], queryFn: () => api<MyTicket[]>('/api/me/tickets') })

  return (
    <div>
      <PageTitle subtitle="Show the QR code at the entrance. Each code works once.">My tickets</PageTitle>
      {tickets.isLoading && <Spinner />}
      {tickets.isError && <Alert>Couldn't load your tickets.</Alert>}
      {tickets.data?.length === 0 && (
        <Alert kind="info">
          No tickets yet. <Link to="/" className="font-semibold underline">Browse events</Link>
        </Alert>
      )}
      <div className="grid gap-5 md:grid-cols-2">
        {tickets.data?.map((t) => (
          <div key={t.id} className="card flex gap-4 p-4">
            <div className="shrink-0">
              {t.status === 'Valid' ? (
                <TicketQr ticketId={t.id} />
              ) : (
                <div className="flex h-[180px] w-[180px] items-center justify-center rounded bg-slate-100 text-sm text-slate-500">
                  {t.status === 'Used' ? 'Already used' : 'Not valid'}
                </div>
              )}
            </div>
            <div className="min-w-0 space-y-1">
              <StatusBadge status={t.status} />
              <h2 className="font-bold leading-snug">{t.eventTitle}</h2>
              <p className="text-sm text-slate-600">{formatDateTime(t.startsAt)}</p>
              <p className="text-sm text-slate-600">
                {t.venue}, {t.city}
              </p>
              <p className="text-sm font-semibold">{t.ticketTypeName}</p>
              {t.usedAt && <p className="text-xs text-slate-500">Scanned {formatDateTime(t.usedAt)}</p>}
              <p className="truncate pt-1 font-mono text-[10px] text-slate-400">#{t.id}</p>
            </div>
          </div>
        ))}
      </div>
    </div>
  )
}
