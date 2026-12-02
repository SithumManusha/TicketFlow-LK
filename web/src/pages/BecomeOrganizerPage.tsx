import { useMutation } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, ApiError } from '../api/client'
import { Alert, Field, PageTitle } from '../components/ui'

/** Apply to become an organizer. An admin approves it; then the Organizer role appears after your next login/refresh. */
export function BecomeOrganizerPage() {
  const [orgName, setOrgName] = useState('')
  const [phone, setPhone] = useState('')

  const apply = useMutation({
    mutationFn: () => api('/api/organizers/apply', { method: 'POST', body: { orgName, phone } }),
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    apply.mutate()
  }

  const error = apply.error instanceof ApiError ? apply.error : null

  return (
    <div className="mx-auto max-w-md">
      <PageTitle subtitle="Sell tickets for your own events">Become an organizer</PageTitle>
      {apply.isSuccess ? (
        <Alert kind="success">
          Thanks! Your request was sent to the TicketFlow team. You'll get an email when it's approved; then log out and back in to
          see the Organizer menu.
        </Alert>
      ) : (
        <form onSubmit={submit} className="card space-y-4 p-6">
          {error && <Alert>{error.status === 409 ? 'You have already applied.' : error.allMessages}</Alert>}
          <Field label="Organization name" required value={orgName} onChange={(e) => setOrgName(e.target.value)} error={error?.fieldError('OrgName')} />
          <Field label="Phone" required placeholder="+94 77 123 4567" value={phone} onChange={(e) => setPhone(e.target.value)} error={error?.fieldError('Phone')} />
          <button type="submit" className="btn-primary w-full" disabled={apply.isPending}>
            {apply.isPending ? 'Sending…' : 'Apply'}
          </button>
        </form>
      )}
    </div>
  )
}
