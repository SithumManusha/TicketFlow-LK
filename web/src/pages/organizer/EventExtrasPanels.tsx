import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, ApiError } from '../../api/client'
import type { CheckInCount, EventDetail, EventStaffResult } from '../../api/types'
import { EventImage } from '../../components/EventCard'
import { LiveDot } from '../../components/LiveDot'
import { useLiveCheckIns } from '../../components/useLive'
import { Alert } from '../../components/ui'
import { useToast } from '../../components/ui/toast'

/** Upload/replace the cover image (JPG/PNG/WebP, max 2 MB; the API checks the real file type). */
export function ImagePanel({ event }: { event: EventDetail }) {
  const queryClient = useQueryClient()
  const [file, setFile] = useState<File | null>(null)
  const toast = useToast()

  const upload = useMutation({
    mutationFn: () => {
      const form = new FormData()
      form.append('File', file!) // the field name the API expects
      return api<EventDetail>(`/api/organizer/events/${event.id}/image`, { method: 'POST', body: form })
    },
    onSuccess: (saved) => {
      queryClient.setQueryData(['organizer-event', event.id], saved)
      setFile(null)
      toast.success('Cover image updated.')
    },
  })

  return (
    <div className="card space-y-3 overflow-hidden p-6">
      <h2 className="text-lg font-bold">Cover image</h2>
      <div className="overflow-hidden rounded-lg">
        <EventImage imageUrl={event.imageUrl} title={event.title} />
      </div>
      <input type="file" accept="image/jpeg,image/png,image/webp" onChange={(e) => setFile(e.target.files?.[0] ?? null)} className="text-sm" aria-label="Image file" />
      <button type="button" className="btn-secondary" disabled={!file || upload.isPending} onClick={() => upload.mutate()}>
        {upload.isPending ? 'Uploading…' : 'Upload'}
      </button>
      {upload.error instanceof ApiError && <Alert>{upload.error.allMessages}</Alert>}
    </div>
  )
}

/** Give a registered user the GateStaff role for this event (they can then scan tickets). */
export function StaffPanel({ eventId }: { eventId: string }) {
  const [email, setEmail] = useState('')
  const toast = useToast()
  const assign = useMutation({
    mutationFn: () => api<EventStaffResult>(`/api/organizer/events/${eventId}/staff`, { method: 'POST', body: { email } }),
    onSuccess: () => {
      toast.success(`Gate access given to ${email}.`)
      setEmail('')
    },
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    assign.mutate()
  }

  return (
    <form onSubmit={submit} className="card space-y-3 p-6">
      <h2 className="text-lg font-bold">Gate staff</h2>
      <p className="text-sm text-ink-muted">The person must already have a TicketFlow account.</p>
      <div className="flex gap-2">
        <input className="input" type="email" placeholder="staff@example.com" value={email} onChange={(e) => setEmail(e.target.value)} aria-label="Staff email" />
        <button type="submit" className="btn-secondary" disabled={!email || assign.isPending}>
          Assign
        </button>
      </div>
      {assign.data && (
        <Alert kind="success">
          {assign.data.email} {assign.data.alreadyAssigned ? 'was already assigned.' : 'can now scan tickets for this event.'}
        </Alert>
      )}
      {assign.error instanceof ApiError && <Alert>{assign.error.allMessages}</Alert>}
    </form>
  )
}

/** How many people are in, updated live as gate staff scan tickets (SignalR). */
export function CheckInPanel({ eventId }: { eventId: string }) {
  const count = useQuery({
    queryKey: ['checkin-count', eventId],
    queryFn: () => api<CheckInCount>(`/api/organizer/events/${eventId}/checkins/count`),
  })
  const live = useLiveCheckIns(eventId)

  return (
    <div className="card flex items-center justify-between p-6">
      <div>
        <h2 className="flex items-center gap-2 text-lg font-bold">
          Check-ins <LiveDot live={live} />
        </h2>
        <p className="text-sm text-ink-muted">People scanned in at the gate</p>
      </div>
      <p className="text-3xl font-extrabold tabular-nums text-brand-700">
        {count.data ? `${count.data.checkedIn} / ${count.data.ticketsIssued}` : '…'}
      </p>
    </div>
  )
}
