import { useQuery } from '@tanstack/react-query'
import { useEffect } from 'react'
import { useTranslation } from 'react-i18next'
import { apiBlob } from '../api/client'

/**
 * Shows a ticket's QR code. The image endpoint needs the access token, and an
 * <img src="..."> tag can't send an Authorization header. So we download the PNG
 * with fetch (which can), turn it into a temporary "blob:" URL, and show that.
 */
export function TicketQr({ ticketId, size = 180 }: { ticketId: string; size?: number }) {
  const { t } = useTranslation()
  const qr = useQuery({
    queryKey: ['ticket-qr', ticketId],
    queryFn: async () => URL.createObjectURL(await apiBlob(`/api/me/tickets/${ticketId}/qr`)),
    staleTime: Infinity,
    gcTime: 0, // drop it from the cache as soon as nothing shows it
  })

  // Free the blob's memory when this component goes away.
  useEffect(() => {
    const url = qr.data
    return () => {
      if (url) URL.revokeObjectURL(url)
    }
  }, [qr.data])

  if (qr.isError) return <p className="text-sm text-rose-600">{t('tickets.qrUnavailable')}</p>
  if (!qr.data) return <div style={{ width: size, height: size }} className="animate-pulse rounded bg-surface-muted" />
  return <img src={qr.data} alt={t('tickets.qrAlt')} width={size} height={size} className="rounded bg-surface" />
}
