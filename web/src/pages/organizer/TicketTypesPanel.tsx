import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { api, ApiError } from '../../api/client'
import type { EventDetail, TicketType } from '../../api/types'
import { Alert } from '../../components/ui'
import { formatLkr } from '../../lib/format'

/** List, add and edit ticket types (name, price, capacity). */
export function TicketTypesPanel({ event }: { event: EventDetail }) {
  const editable = event.status !== 'Cancelled'
  const { t } = useTranslation()

  return (
    <div className="card p-6">
      <h2 className="mb-3 text-lg font-bold">{t('organizer.ticketTypes')}</h2>
      {event.ticketTypes.length === 0 && <p className="mb-3 text-sm text-ink-muted">{t('organizer.noTicketTypes')}</p>}
      <div className="space-y-2">
        {event.ticketTypes.map((tt) => (
          <TicketTypeRow key={tt.id} eventId={event.id} ticketType={tt} editable={editable} />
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

function TicketTypeRow({ eventId, ticketType: tt, editable }: { eventId: string; ticketType: TicketType; editable: boolean }) {
  const [editing, setEditing] = useState(false)
  const { t } = useTranslation()

  if (editing) {
    return <TicketTypeForm eventId={eventId} existing={tt} onDone={() => setEditing(false)} />
  }

  return (
    <div className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-line px-3 py-2">
      <div>
        <span className="font-semibold">{tt.name}</span> <span className="text-sm text-ink-muted">· {formatLkr(tt.priceLkr)}</span>
      </div>
      <div className="flex items-center gap-3 text-sm text-ink-muted">
        <span>
          {t('organizer.typeCounts', { sold: tt.sold, held: tt.held, available: tt.available, capacity: tt.capacity })}
        </span>
        {editable && (
          <button type="button" className="font-semibold text-brand-700" onClick={() => setEditing(true)}>
            {t('organizer.edit')}
          </button>
        )}
      </div>
    </div>
  )
}

/** Add form (no `existing`) or inline edit form. */
function TicketTypeForm({ eventId, existing, onDone }: { eventId: string; existing?: TicketType; onDone?: () => void }) {
  const { t } = useTranslation()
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
    <form onSubmit={submit} className="mt-3 space-y-2 rounded-lg bg-surface-muted p-3">
      <div className="grid gap-2 sm:grid-cols-4">
        <input className="input" placeholder={t('organizer.typeName')} value={values.name} onChange={(e) => setValues({ ...values, name: e.target.value })} aria-label={t('organizer.typeNameLabel')} />
        <input className="input" placeholder={t('organizer.priceLkr')} type="number" min="0" step="0.01" value={values.priceLkr} onChange={(e) => setValues({ ...values, priceLkr: e.target.value })} aria-label={t('organizer.priceLkr')} />
        <input className="input" placeholder={t('organizer.capacity')} type="number" min="1" value={values.capacity} onChange={(e) => setValues({ ...values, capacity: e.target.value })} aria-label={t('organizer.capacity')} />
        <div className="flex gap-2">
          <button type="submit" className="btn-primary flex-1" disabled={save.isPending}>
            {existing ? t('common.save') : t('organizer.add')}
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
