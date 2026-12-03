import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { api } from '../api/client'
import type { Order } from '../api/types'
import { StatusBadge } from '../components/StatusBadge'
import { Alert, PageTitle, Spinner } from '../components/ui'
import { formatDateTime, formatLkr } from '../lib/format'

export function MyOrdersPage() {
  const orders = useQuery({ queryKey: ['my-orders'], queryFn: () => api<Order[]>('/api/me/orders') })

  return (
    <div>
      <PageTitle>My orders</PageTitle>
      {orders.isLoading && <Spinner />}
      {orders.isError && <Alert>Couldn't load your orders.</Alert>}
      {orders.data?.length === 0 && <Alert kind="info">You haven't ordered anything yet.</Alert>}
      <div className="space-y-3">
        {orders.data?.map((o) => (
          <div key={o.id} className="card flex flex-wrap items-center justify-between gap-3 p-4">
            <div>
              <div className="flex items-center gap-2">
                <h2 className="font-bold">{o.eventTitle}</h2>
                <StatusBadge status={o.status} />
              </div>
              <p className="text-sm text-ink-muted">
                {o.items.map((i) => `${i.quantity} × ${i.ticketTypeName}`).join(', ')} ·{' '}
                {o.discountLkr > 0 && (
                  // Show what was saved: original price struck through, then the paid price.
                  <span className="mr-1 text-ink-subtle line-through">{formatLkr(o.subtotalLkr)}</span>
                )}
                <span className="font-semibold text-ink">{formatLkr(o.totalLkr)}</span>
              </p>
              {o.discountLkr > 0 && (
                <p className="text-xs text-emerald-600 dark:text-emerald-400">
                  Promo {o.promoCode}: − {formatLkr(o.discountLkr)}
                </p>
              )}
              <p className="text-xs text-ink-subtle">Ordered {formatDateTime(o.createdAt)}</p>
            </div>
            {o.status === 'Pending' && (
              <Link to={`/orders/${o.id}/pay`} className="btn-primary">
                Pay now
              </Link>
            )}
            {o.status === 'Paid' && (
              <Link to="/my/tickets" className="btn-secondary">
                View tickets
              </Link>
            )}
          </div>
        ))}
      </div>
    </div>
  )
}
