import { useTranslation } from 'react-i18next'
import { Badge } from './ui'

type Tone = Parameters<typeof Badge>[0]['tone']

/** A small coloured pill for statuses (Pending, Paid, Valid, Used, Published, ...). */
export function StatusBadge({ status }: { status: string }) {
  const { t } = useTranslation()
  const tone: Tone =
    (
      {
        Paid: 'success',
        Valid: 'success',
        Published: 'success',
        Approved: 'success',
        Accepted: 'success',
        Pending: 'warning',
        Waiting: 'warning',
        Offered: 'brand',
        Transferred: 'info',
        Refunded: 'info',
        Cancelled: 'danger',
        Rejected: 'danger',
      } as Record<string, Tone>
    )[status] ?? 'neutral'

  // Known statuses are translated (status.Paid ...); anything new is shown as the API sent it.
  return <Badge tone={tone}>{t(`status.${status}`, { defaultValue: status })}</Badge>
}
