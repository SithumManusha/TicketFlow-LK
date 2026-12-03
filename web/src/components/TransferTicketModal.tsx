import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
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

  const transfer = useMutation({
    mutationFn: () => api<{ recipientEmail: string }>(`/api/me/tickets/${ticket.id}/transfer`, { method: 'POST', body: { email } }),
    onSuccess: (result) => {
      toast.success(`Ticket sent to ${result.recipientEmail}.`)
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
        ↗ Transfer
      </button>
      <Modal open={open} onClose={() => setOpen(false)} title="Transfer this ticket">
        <form onSubmit={submit} className="space-y-4">
          <p className="text-sm text-ink-muted">
            Give your <strong>{ticket.ticketTypeName}</strong> ticket for <strong>{ticket.eventTitle}</strong> to someone with a TicketFlow account. Your QR code
            stops working straight away and they get a new one. A ticket can change hands at most twice.
          </p>
          <label className="block text-sm font-medium">
            Their email
            <input type="email" required autoFocus className="input mt-1" value={email} onChange={(e) => setEmail(e.target.value)} placeholder="friend@example.com" />
          </label>
          {transfer.error instanceof ApiError && <Alert>{transfer.error.allMessages}</Alert>}
          <div className="flex justify-end gap-2">
            <button type="button" className="btn-ghost" onClick={() => setOpen(false)}>
              Cancel
            </button>
            <button type="submit" className="btn-primary" disabled={transfer.isPending}>
              {transfer.isPending ? 'Sending…' : 'Transfer ticket'}
            </button>
          </div>
        </form>
      </Modal>
    </>
  )
}
