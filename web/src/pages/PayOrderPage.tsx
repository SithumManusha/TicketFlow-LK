import { useMutation, useQuery } from '@tanstack/react-query'
import { useEffect, useRef } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { api, ApiError } from '../api/client'
import type { Checkout, Order } from '../api/types'
import { useToast } from '../components/ui/toast'
import { useCountdown } from '../components/useCountdown'
import { Alert, PageTitle, Spinner } from '../components/ui'
import { formatCountdown, formatLkr } from '../lib/format'

/**
 * After reserving: shows the order and starts the Stripe checkout.
 * - Payments configured  -> we redirect the browser to Stripe's payment page.
 * - Not configured (503) -> friendly message, the hold countdown and a Cancel button.
 */
export function PayOrderPage() {
  const { id } = useParams()
  const navigate = useNavigate()
  const started = useRef(false)
  const toast = useToast()

  const order = useQuery({ queryKey: ['order', id], queryFn: () => api<Order>(`/api/orders/${id}`) })

  const checkout = useMutation({
    mutationFn: () => api<Checkout>(`/api/orders/${id}/checkout`, { method: 'POST' }),
    // Leave our app and go to Stripe. Stripe sends the buyer back to /checkout/success.
    onSuccess: (result) => window.location.assign(result.checkoutUrl),
  })

  const cancel = useMutation({
    mutationFn: () => api(`/api/orders/${id}`, { method: 'DELETE' }),
    onSuccess: () => {
      toast.show('Order cancelled. The seats are free again.')
      navigate(order.data ? `/events/${order.data.eventId}` : '/')
    },
  })

  // Start checkout automatically once, as soon as we know the order is Pending.
  useEffect(() => {
    if (order.data?.status === 'Pending' && !started.current) {
      started.current = true
      checkout.mutate()
    }
  }, [order.data?.status, checkout])

  const secondsLeft = useCountdown(order.data?.expiresAt)

  if (order.isLoading) return <Spinner />
  if (!order.data) return <Alert>Order not found.</Alert>

  const o = order.data
  const paymentsOff = checkout.error instanceof ApiError && checkout.error.status === 503

  return (
    <div className="mx-auto max-w-xl">
      <PageTitle subtitle={o.eventTitle}>Complete your order</PageTitle>

      <div className="card space-y-3 p-6">
        {o.items.map((item) => (
          <div key={item.ticketTypeId} className="flex justify-between text-sm">
            <span>
              {item.quantity} × {item.ticketTypeName}
            </span>
            <span>{formatLkr(item.lineTotalLkr)}</span>
          </div>
        ))}
        {o.discountLkr > 0 && (
          <>
            <div className="flex justify-between border-t border-line pt-3 text-sm text-ink-muted">
              <span>Subtotal</span>
              <span>{formatLkr(o.subtotalLkr)}</span>
            </div>
            <div className="flex justify-between text-sm font-semibold text-lagoon-700 dark:text-lagoon-300">
              <span>
                Promo <span className="rounded bg-lagoon-600/15 px-1.5 py-0.5 font-mono text-xs">{o.promoCode}</span>
              </span>
              <span>− {formatLkr(o.discountLkr)}</span>
            </div>
          </>
        )}
        <div className="flex justify-between border-t border-line pt-3 font-bold">
          <span>Total</span>
          <span>{formatLkr(o.totalLkr)}</span>
        </div>

        {o.status !== 'Pending' && <Alert kind="info">This order is {o.status}.</Alert>}

        {o.status === 'Pending' && (
          <p className="text-sm text-ink-muted">
            Your seats are held for <strong className="tabular-nums">{formatCountdown(secondsLeft)}</strong>.
          </p>
        )}

        {checkout.isPending && <Alert kind="info">Taking you to the secure payment page…</Alert>}

        {paymentsOff && (
          <Alert kind="info">
            <strong>Payments are not configured in this environment.</strong> Your seats are reserved, but online payment needs Stripe
            test keys on the server. You can cancel the order to release the seats.
          </Alert>
        )}

        {checkout.isError && !paymentsOff && (
          <Alert>{checkout.error instanceof ApiError ? checkout.error.message : 'Could not start the payment.'}</Alert>
        )}

        {o.status === 'Pending' && (
          <div className="flex flex-wrap gap-2 pt-2">
            {checkout.isError && !paymentsOff && (
              <button type="button" className="btn-primary" onClick={() => checkout.mutate()}>
                Try again
              </button>
            )}
            <button type="button" className="btn-secondary" disabled={cancel.isPending} onClick={() => cancel.mutate()}>
              {cancel.isPending ? 'Cancelling…' : 'Cancel order'}
            </button>
          </div>
        )}

        <Link to="/my/orders" className="block pt-2 text-sm font-semibold text-brand-700">
          My orders →
        </Link>
      </div>
    </div>
  )
}
