import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router'
import { api, ApiError } from '../../api/client'
import type { Category, EventDetail, EventInput } from '../../api/types'
import { StatusBadge } from '../../components/StatusBadge'
import { useToast } from '../../components/ui/toast'
import { Alert, Field, PageTitle, Spinner } from '../../components/ui'
import { fromLocalInputValue, toLocalInputValue } from '../../lib/format'
import { CheckInPanel, ImagePanel, StaffPanel } from './EventExtrasPanels'
import { AttendeesPanel, SalesPanel } from './SalesPanels'
import { PromoCodesPanel } from './PromoCodesPanel'
import { TicketTypesPanel } from './TicketTypesPanel'

/**
 * /organizer/events/new  -> empty form, creates a Draft
 * /organizer/events/:id  -> edit form + ticket types, publish/cancel, image, staff, check-ins
 */
export function EventEditorPage() {
  const { id } = useParams()
  const isNew = !id
  const { t } = useTranslation()

  const event = useQuery({
    queryKey: ['organizer-event', id],
    queryFn: () => api<EventDetail>(`/api/organizer/events/${id}`),
    enabled: !isNew,
  })

  if (!isNew && event.isLoading) return <Spinner />
  if (!isNew && !event.data) return <Alert>{t('eventDetail.notFound')}</Alert>

  return (
    <div className="space-y-6">
      <Link to="/organizer" className="text-sm font-semibold text-brand-700">
        ← {t('organizer.myEvents')}
      </Link>
      <div className="flex flex-wrap items-center gap-3">
        <PageTitle>{isNew ? t('organizer.newEvent') : event.data!.title}</PageTitle>
        {event.data && <StatusBadge status={event.data.status} />}
      </div>

      {/* Sales dashboard first: it's what organizers look at most once an event is live. */}
      {event.data && event.data.status !== 'Draft' && <SalesPanel eventId={event.data.id} />}

      {/* "key" resets the form when switching between events. */}
      <EventDetailsForm key={id ?? 'new'} existing={event.data} />

      {event.data && (
        <>
          <StatusPanel event={event.data} />
          <TicketTypesPanel event={event.data} />
          {event.data.status !== 'Cancelled' && <PromoCodesPanel eventId={event.data.id} />}
          <div className="grid gap-6 lg:grid-cols-2">
            <ImagePanel event={event.data} />
            <StaffPanel eventId={event.data.id} />
          </div>
          <CheckInPanel eventId={event.data.id} />
          <AttendeesPanel eventId={event.data.id} eventTitle={event.data.title} />
        </>
      )}
    </div>
  )
}

/** Title, description, place and times. Shows the API's validation error under each field. */
function EventDetailsForm({ existing }: { existing?: EventDetail }) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const categories = useQuery({ queryKey: ['categories'], queryFn: () => api<Category[]>('/api/categories', { auth: false }) })
  const { t } = useTranslation()

  const [form, setForm] = useState({
    categoryId: existing?.categoryId ?? 1,
    title: existing?.title ?? '',
    description: existing?.description ?? '',
    city: existing?.city ?? '',
    venue: existing?.venue ?? '',
    startsAt: existing ? toLocalInputValue(existing.startsAt) : '',
    endsAt: existing ? toLocalInputValue(existing.endsAt) : '',
  })

  const toast = useToast()
  const save = useMutation({
    mutationFn: () => {
      const body: EventInput = { ...form, startsAt: fromLocalInputValue(form.startsAt), endsAt: fromLocalInputValue(form.endsAt) }
      return existing
        ? api<EventDetail>(`/api/organizer/events/${existing.id}`, { method: 'PUT', body })
        : api<EventDetail>('/api/organizer/events', { method: 'POST', body })
    },
    onSuccess: (saved) => {
      toast.success(existing ? t('organizer.eventSaved') : t('organizer.draftCreated'))
      queryClient.invalidateQueries({ queryKey: ['organizer-events'] })
      queryClient.setQueryData(['organizer-event', saved.id], saved)
      if (!existing) navigate(`/organizer/events/${saved.id}`, { replace: true })
    },
  })

  const error = save.error instanceof ApiError ? save.error : null
  const set = (key: keyof typeof form) => (e: { target: { value: string } }) => setForm((f) => ({ ...f, [key]: e.target.value }))

  const submit = (e: FormEvent) => {
    e.preventDefault()
    save.mutate()
  }

  const readOnly = existing?.status === 'Cancelled'

  // Errors for fields we show inline go under the field; anything else (e.g. a JSON
  // format problem) goes in a banner so it's never silently lost.
  const inlineFields = ['title', 'description', 'categoryid', 'city', 'venue', 'startsat', 'endsat']
  const otherErrors = error
    ? Object.entries(error.fieldErrors)
        .filter(([key]) => !inlineFields.includes(key.toLowerCase()))
        .flatMap(([, messages]) => messages)
    : []

  return (
    <form onSubmit={submit} className="card grid gap-4 p-6 md:grid-cols-2">
      {error && Object.keys(error.fieldErrors).length === 0 && (
        <div className="md:col-span-2">
          <Alert>{error.message}</Alert>
        </div>
      )}
      {otherErrors.length > 0 && (
        <div className="md:col-span-2">
          <Alert>{otherErrors.join(' ')}</Alert>
        </div>
      )}
      {save.isSuccess && existing && (
        <div className="md:col-span-2">
          <Alert kind="success">{t('organizer.saved')}</Alert>
        </div>
      )}

      <div className="md:col-span-2">
        <Field label={t('organizer.fieldTitle')} value={form.title} onChange={set('title')} error={error?.fieldError('Title')} disabled={readOnly} />
      </div>
      <label className="block md:col-span-2">
        <span className="mb-1 block text-sm font-medium text-ink-muted">{t('organizer.description')}</span>
        <textarea className="input min-h-28" value={form.description} onChange={set('description')} disabled={readOnly} />
        {error?.fieldError('Description') && <span className="mt-1 block text-xs text-rose-600">{error.fieldError('Description')}</span>}
      </label>
      <label className="block">
        <span className="mb-1 block text-sm font-medium text-ink-muted">{t('home.category')}</span>
        <select
          className="input"
          value={form.categoryId}
          onChange={(e) => setForm((f) => ({ ...f, categoryId: Number(e.target.value) }))}
          disabled={readOnly}
        >
          {categories.data?.map((c) => (
            <option key={c.id} value={c.id}>
              {t(`categories.${c.name}`, { defaultValue: c.name })}
            </option>
          ))}
        </select>
        {error?.fieldError('CategoryId') && <span className="mt-1 block text-xs text-rose-600">{error.fieldError('CategoryId')}</span>}
      </label>
      <Field label={t('home.city')} value={form.city} onChange={set('city')} error={error?.fieldError('City')} disabled={readOnly} />
      <div className="md:col-span-2">
        <Field label={t('organizer.venue')} value={form.venue} onChange={set('venue')} error={error?.fieldError('Venue')} disabled={readOnly} />
      </div>
      {/* "required": an empty date can't even be read as a date by the API, so the browser asks first. */}
      <Field label={t('organizer.starts')} type="datetime-local" required value={form.startsAt} onChange={set('startsAt')} error={error?.fieldError('StartsAt')} disabled={readOnly} />
      <Field label={t('organizer.ends')} type="datetime-local" required value={form.endsAt} onChange={set('endsAt')} error={error?.fieldError('EndsAt')} disabled={readOnly} />

      {!readOnly && (
        <div className="md:col-span-2">
          <button type="submit" className="btn-primary" disabled={save.isPending}>
            {save.isPending ? t('common.saving') : existing ? t('organizer.saveChanges') : t('organizer.createDraft')}
          </button>
        </div>
      )}
    </form>
  )
}

/** Publish (Draft -> Published) or cancel the event. Rule errors come back as 409 with a message. */
function StatusPanel({ event }: { event: EventDetail }) {
  const queryClient = useQueryClient()
  const toast = useToast()
  const { t } = useTranslation()
  const change = useMutation({
    mutationFn: (action: 'publish' | 'cancel') => api<EventDetail>(`/api/organizer/events/${event.id}/${action}`, { method: 'POST' }),
    onSuccess: (saved) => {
      toast.success(saved.status === 'Published' ? t('organizer.published') : t('organizer.cancelled'))
      queryClient.setQueryData(['organizer-event', event.id], saved)
      queryClient.invalidateQueries({ queryKey: ['organizer-events'] })
    },
  })

  if (event.status === 'Cancelled') {
    return <Alert>{t('organizer.isCancelled')}</Alert>
  }

  return (
    <div className="card flex flex-wrap items-center gap-3 p-4">
      {event.status === 'Draft' ? (
        <>
          <p className="text-sm text-ink-muted">{t('organizer.draftHint')}</p>
          <button type="button" className="btn-primary" onClick={() => change.mutate('publish')} disabled={change.isPending}>
            {t('organizer.publish')}
          </button>
        </>
      ) : (
        <p className="text-sm text-ink-muted">
          {t('organizer.publishedLabel')}{' '}
          <Link to={`/events/${event.id}`} className="font-semibold text-brand-700">
            {t('organizer.viewPublic')}
          </Link>
        </p>
      )}
      <button
        type="button"
        className="btn-secondary ml-auto"
        onClick={() => window.confirm(t('organizer.confirmCancel')) && change.mutate('cancel')}
        disabled={change.isPending}
      >
        {t('organizer.cancelEvent')}
      </button>
      {change.error instanceof ApiError && (
        <div className="w-full">
          <Alert>{change.error.message}</Alert>
        </div>
      )}
    </div>
  )
}
