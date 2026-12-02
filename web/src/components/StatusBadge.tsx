import { Badge } from './ui'

type Tone = Parameters<typeof Badge>[0]['tone']

/** A small coloured pill for statuses (Pending, Paid, Valid, Used, Published, ...). */
export function StatusBadge({ status }: { status: string }) {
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

  return <Badge tone={tone}>{status}</Badge>
}
