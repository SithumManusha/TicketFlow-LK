import { useMutation, useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { Trans, useTranslation } from 'react-i18next'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { api } from '../api/client'
import type { Order } from '../api/types'
import { Alert, PageTitle, Spinner } from '../components/ui'
import { formatDateTime } from '../lib/format'

const POLL_EVERY_MS = 2000
const GIVE_UP_AFTER_MS = 30_000

/**
 * Stripe sends the buyer here after paying. Stripe tells OUR SERVER about the payment
 * separately (webhook), which can take a few seconds, so we ask the API every 2 s
 * until the order says Paid (or give up after ~30 s with a friendly message).
 */
export function CheckoutSuccessPage() {
  const orderId = useSearchParams()[0].get('orderId')
  const { t } = useTranslation()

  // Flips to true after 30 s: then we stop polling and show "still waiting".
  const [gaveUp, setGaveUp] = useState(false)
  useEffect(() => {
    const timer = window.setTimeout(() => setGaveUp(true), GIVE_UP_AFTER_MS)
    return () => window.clearTimeout(timer)
  }, [])

  const order = useQuery({
    queryKey: ['order', orderId],
    queryFn: () => api<Order>(`/api/orders/${orderId}`),
    enabled: !!orderId,
    refetchInterval: (query) => {
      const status = query.state.data?.status
      if (status && status !== 'Pending') return false // final answer: stop polling
      return gaveUp ? false : POLL_EVERY_MS
    },
  })

  const status = order.data?.status
  const timedOut = status === 'Pending' && gaveUp

  return (
    <div className="mx-auto max-w-lg text-center">
      <PageTitle>{t('checkoutResult.thanks')}</PageTitle>
      <div className="card space-y-4 p-6">
        {!orderId && <Alert>{t('checkoutResult.missingId')}</Alert>}
        {status === 'Paid' && (
          <>
            <Alert kind="success">{t('checkoutResult.confirmed')}</Alert>
            <Link to="/my/tickets" className="btn-primary">
              {t('checkoutResult.viewTickets')}
            </Link>
          </>
        )}
        {status === 'Pending' && !timedOut && <Spinner label={t('checkoutResult.confirming')} />}
        {timedOut && (
          <Alert kind="info">
            <Trans i18nKey="checkoutResult.notYet" components={{ link: <Link className="underline" to="/my/orders" /> }} />
          </Alert>
        )}
        {status === 'Refunded' && <Alert>{t('checkoutResult.refunded')}</Alert>}
        {(status === 'Cancelled' || status === 'Expired') && <Alert>{t('checkout.orderIs', { status: t(`status.${status}`) })}</Alert>}
      </div>
    </div>
  )
}

/** Stripe sends the buyer here if they click "back" on the payment page. */
export function CheckoutCancelPage() {
  const orderId = useSearchParams()[0].get('orderId')
  const navigate = useNavigate()
  const { t } = useTranslation()

  const order = useQuery({
    queryKey: ['order', orderId],
    queryFn: () => api<Order>(`/api/orders/${orderId}`),
    enabled: !!orderId,
  })

  const cancel = useMutation({
    mutationFn: () => api(`/api/orders/${orderId}`, { method: 'DELETE' }),
    onSuccess: () => navigate(order.data ? `/events/${order.data.eventId}` : '/'),
  })

  return (
    <div className="mx-auto max-w-lg text-center">
      <PageTitle>{t('checkoutResult.notCompleted')}</PageTitle>
      <div className="card space-y-4 p-6">
        {order.data?.status === 'Pending' ? (
          <>
            <p>{t('checkoutResult.stillHeld', { time: formatDateTime(order.data.expiresAt) })}</p>
            <div className="flex justify-center gap-2">
              <Link to={`/orders/${orderId}/pay`} className="btn-primary">
                {t('checkoutResult.payAgain')}
              </Link>
              <button type="button" className="btn-secondary" onClick={() => cancel.mutate()} disabled={cancel.isPending}>
                {t('checkout.cancelOrder')}
              </button>
            </div>
          </>
        ) : (
          <Link to="/" className="btn-secondary">
            {t('common.backToEvents')}
          </Link>
        )}
      </div>
    </div>
  )
}
