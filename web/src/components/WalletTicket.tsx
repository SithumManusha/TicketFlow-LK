import type { ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import type { MyTicket } from '../api/types'
import { eventColors } from '../lib/eventColors'
import { dateParts } from '../lib/format'
import { StatusBadge } from './StatusBadge'
import { TicketQr } from './TicketQr'

/**
 * A ticket that looks like a phone-wallet pass: a coloured top with the event,
 * a dashed "tear line" with notches cut out of both sides (CSS mask, see
 * .ticket-notches in index.css), and the QR code on a white stub below.
 * The QR stays on white in dark mode too, because scanners need the contrast.
 */
export function WalletTicket({ ticket, actions }: { ticket: MyTicket; actions?: ReactNode }) {
  const { t } = useTranslation()
  const colors = eventColors(ticket.eventId)
  const d = dateParts(ticket.startsAt)
  const valid = ticket.status === 'Valid'

  return (
    <article
      aria-label={t('tickets.ticketFor', { event: ticket.eventTitle })}
      className={`ticket-notches mx-auto w-full max-w-sm overflow-hidden rounded-3xl shadow-xl shadow-black/10 ${valid ? '' : 'opacity-75 grayscale-[60%]'}`}
      style={{ ['--notch-y' as string]: '236px' }}
    >
      {/* Top: event colours */}
      <div className="relative h-[236px] p-5 text-white" style={{ background: colors.gradient }}>
        <div className="flex items-start justify-between">
          <span className="font-display text-sm font-bold tracking-wide opacity-90">
            TicketFlow<span className="text-saffron-200">LK</span>
          </span>
          <span className="rounded-full bg-white/20 px-3 py-1 text-xs font-bold uppercase tracking-wider backdrop-blur">{ticket.ticketTypeName}</span>
        </div>
        <h2 className="mt-5 line-clamp-2 font-display text-2xl font-extrabold leading-tight">{ticket.eventTitle}</h2>
        <dl className="absolute inset-x-5 bottom-5 grid grid-cols-3 gap-2 text-sm">
          <div>
            <dt className="text-[10px] font-semibold uppercase tracking-wider opacity-75">{t('tickets.date')}</dt>
            <dd className="font-bold">
              {d.day} {d.month}
            </dd>
          </div>
          <div>
            <dt className="text-[10px] font-semibold uppercase tracking-wider opacity-75">{t('tickets.time')}</dt>
            <dd className="font-bold">{d.time}</dd>
          </div>
          <div>
            <dt className="text-[10px] font-semibold uppercase tracking-wider opacity-75">{t('tickets.city')}</dt>
            <dd className="truncate font-bold">{ticket.city}</dd>
          </div>
        </dl>
      </div>

      {/* Tear line */}
      <div className="relative h-0 border-t-2 border-dashed border-black/15 bg-white" aria-hidden />

      {/* Stub with QR */}
      <div className="flex flex-col items-center gap-3 bg-white px-5 pb-5 pt-5 text-slate-900">
        {valid ? (
          <TicketQr ticketId={ticket.id} size={200} />
        ) : (
          <div className="flex h-[200px] w-[200px] flex-col items-center justify-center gap-2 rounded-xl bg-slate-100 text-center text-sm font-semibold text-slate-600">
            <span aria-hidden className="text-4xl">
              {ticket.status === 'Used' ? '✅' : '⛔'}
            </span>
            {ticket.status === 'Used' ? t('tickets.alreadyScanned') : t('tickets.ticketStatus', { status: t(`status.${ticket.status}`, { defaultValue: ticket.status }) })}
          </div>
        )}
        <div className="flex w-full items-center justify-between gap-2">
          <p className="truncate text-xs text-slate-600">{ticket.venue}</p>
          <StatusBadge status={ticket.status} />
        </div>
        <p className="w-full truncate font-mono text-[10px] text-slate-500">#{ticket.id}</p>
        {actions && <div className="flex w-full gap-2">{actions}</div>}
      </div>
    </article>
  )
}
