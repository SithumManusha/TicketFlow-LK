import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Trans, useTranslation } from 'react-i18next'
import { api, ApiError } from '../api/client'
import type { MyTicket } from '../api/types'
import { Alert, Modal } from './ui'
import { useToast } from './ui/toast'

/**
 * "Transfer" on a ticket: give it to a friend who has a TicketFlow account.
 * After the transfer this QR code stops working and the friend gets a new one.
 */
export function TransferButton({ ticket }: { ticket: MyTicket }) {
  const [open, setOpen] = useState(false)
  const [email, setEmail] = useState('')
  const queryClient = useQueryClient()
  const toast = useToast()
  const { t } = useTranslation()

  const transfer = useMutation({
    mutationFn: () => api<{ recipientEmail: string }>(`/api/me/tickets/${ticket.id}/transfer`, { method: 'POST', body: { email } }),
    onSuccess: (result) => {
      toast.success(t('transfer.sent', { email: result.recipientEmail }))
      setOpen(false)
      setEmail('')
      queryClient.invalidateQueries({ queryKey: ['my-tickets'] })
    },
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    transfer.mutate()
  }

  return (
    <>
      <button type="button" className="btn-secondary w-full border-slate-300 bg-white text-slate-800 hover:bg-slate-100" onClick={() => setOpen(true)}>
        ↗ {t('transfer.button')}
      </button>
      <Modal open={open} onClose={() => setOpen(false)} title={t('transfer.title')}>
        <form onSubmit={submit} className="space-y-4">
          <p className="text-sm text-ink-muted">
            <Trans
              i18nKey="transfer.explain"
              values={{ ticketType: ticket.ticketTypeName, event: ticket.eventTitle }}
              components={{ strong: <strong /> }}
            />
          </p>
          <label className="block text-sm font-medium">
            {t('transfer.theirEmail')}
            <input type="email" required autoFocus className="input mt-1" value={email} onChange={(e) => setEmail(e.target.value)} placeholder="friend@example.com" />
          </label>
          {transfer.error instanceof ApiError && <Alert>{transfer.error.allMessages}</Alert>}
          <div className="flex justify-end gap-2">
            <button type="button" className="btn-ghost" onClick={() => setOpen(false)}>
              {t('common.cancel')}
            </button>
            <button type="submit" className="btn-primary" disabled={transfer.isPending}>
              {transfer.isPending ? t('transfer.sending') : t('transfer.submit')}
            </button>
          </div>
        </form>
      </Modal>
    </>
  )
}
