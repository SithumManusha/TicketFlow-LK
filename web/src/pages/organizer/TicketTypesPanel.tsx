import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, ApiError } from '../../api/client'
import type { EventDetail, TicketType } from '../../api/types'
import { Alert } from '../../components/Ui'
import { formatLkr } from '../../lib/format'

/** List, add and edit ticket types (name, price, capacity). */
export function TicketTypesPanel({ event }: { event: EventDetail }) {
  const editable = event.status !== 'Cancelled'

  return (
    <div className="card p-6">
      <h2 className="mb-3 text-lg font-bold">Ticket types</h2>
      {event.ticketTypes.length === 0 && <p className="mb-3 text-sm text-slate-600">No ticket types yet.</p>}
      <div className="space-y-2">
        {event.ticketTypes.map((t) => (
          <TicketTypeRow key={t.id} eventId={event.id} ticketType={t} editable={editable} />
        ))}
      </div>
      {editable && <TicketTypeForm eventId={event.id} />}
    </div>
  )
}

type Values = { name: string; priceLkr: string; capacity: string }

function useTicketTypeMutation(eventId: string, path: string, method: 'POST' | 'PUT', onDone?: () => void) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (v: Values) => api(path, { method, body: { name: v.name, priceLkr: Number(v.priceLkr), capacity: Number(v.capacity) } }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['organizer-event', eventId] })
      onDone?.()
    },
  })
}

function TicketTypeRow({ eventId, ticketType: t, editable }: { eventId: string; ticketType: TicketType; editable: boolean }) {
  const [editing, setEditing] = useState(false)

  if (editing) {
    return <TicketTypeForm eventId={eventId} existing={t} onDone={() => setEditing(false)} />
  }

  return (
    <div className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-slate-100 px-3 py-2">
      <div>
        <span className="font-semibold">{t.name}</span> <span className="text-sm text-slate-600">· {formatLkr(t.priceLkr)}</span>
      </div>
      <div className="flex items-center gap-3 text-sm text-slate-600">
        <span>
          {t.sold} sold · {t.held} held · {t.available}/{t.capacity} left
        </span>
        {editable && (
          <button type="button" className="font-semibold text-indigo-700" onClick={() => setEditing(true)}>
            Edit
          </button>
        )}
      </div>
    </div>
  )
}

/** Add form (no `existing`) or inline edit form. */
function TicketTypeForm({ eventId, existing, onDone }: { eventId: string; existing?: TicketType; onDone?: () => void }) {
  const empty: Values = { name: '', priceLkr: '', capacity: '' }
  const [values, setValues] = useState<Values>(
    existing ? { name: existing.name, priceLkr: String(existing.priceLkr), capacity: String(existing.capacity) } : empty,
  )

  const save = useTicketTypeMutation(
    eventId,
    existing ? `/api/organizer/ticket-types/${existing.id}` : `/api/organizer/events/${eventId}/ticket-types`,
    existing ? 'PUT' : 'POST',
    () => (existing ? onDone?.() : setValues(empty)),
  )

  const error = save.error instanceof ApiError ? save.error : null
  const submit = (e: FormEvent) => {
    e.preventDefault()
    save.mutate(values)
  }

  return (
    <form onSubmit={submit} className="mt-3 space-y-2 rounded-lg bg-slate-50 p-3">
      <div className="grid gap-2 sm:grid-cols-4">
        <input className="input" placeholder="Name (e.g. VIP)" value={values.name} onChange={(e) => setValues({ ...values, name: e.target.value })} aria-label="Ticket type name" />
        <input className="input" placeholder="Price LKR" type="number" min="0" step="0.01" value={values.priceLkr} onChange={(e) => setValues({ ...values, priceLkr: e.target.value })} aria-label="Price LKR" />
        <input className="input" placeholder="Capacity" type="number" min="1" value={values.capacity} onChange={(e) => setValues({ ...values, capacity: e.target.value })} aria-label="Capacity" />
        <div className="flex gap-2">
          <button type="submit" className="btn-primary flex-1" disabled={save.isPending}>
            {existing ? 'Save' : 'Add'}
          </button>
          {existing && (
            <button type="button" className="btn-secondary" onClick={onDone}>
              ✕
            </button>
          )}
        </div>
      </div>
      {/* 400 = field errors (e.g. capacity 0), 409 = rule broken (duplicate name, capacity below sold). */}
      {error && <Alert>{error.allMessages}</Alert>}
    </form>
  )
}
