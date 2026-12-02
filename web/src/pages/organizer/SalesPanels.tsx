import { keepPreviousData, useMutation, useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Bar, BarChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { api, apiBlob, ApiError } from '../../api/client'
import type { Attendee, EventStats, PagedResult } from '../../api/types'
import { Alert, Spinner } from '../../components/Ui'
import { formatDateTime, formatLkr } from '../../lib/format'

/** Stat cards, a sales-per-day chart (last 30 days) and the per-ticket-type breakdown. */
export function SalesPanel({ eventId }: { eventId: string }) {
  const stats = useQuery({
    queryKey: ['event-stats', eventId],
    queryFn: () => api<EventStats>(`/api/organizer/events/${eventId}/stats`),
    refetchInterval: 30_000, // keep the numbers fresh while the page is open
  })

  if (stats.isLoading) return <Spinner label="Loading sales…" />
  if (!stats.data) return <Alert>Couldn't load sales numbers.</Alert>
  const s = stats.data

  // Recharts wants an array of plain objects; show dates as "12 Dec".
  const chartData = s.salesPerDay.map((d) => ({
    day: new Date(`${d.date}T00:00:00`).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' }),
    tickets: d.tickets,
    revenue: d.revenueLkr,
  }))

  return (
    <div className="space-y-6">
      <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <StatCard label="Tickets sold" value={`${s.ticketsSold} / ${s.capacity}`} hint={`${s.ticketsHeld} held in checkout`} />
        <StatCard label="Revenue" value={formatLkr(s.revenueLkr)} hint="Paid orders only" />
        <StatCard label="Checked in" value={String(s.checkedIn)} hint={s.ticketsSold > 0 ? `${Math.round((s.checkedIn / s.ticketsSold) * 100)}% of sold` : '—'} />
        <StatCard label="Seats left" value={String(s.available)} hint={`${Math.round((s.available / Math.max(1, s.capacity)) * 100)}% of capacity`} />
      </div>

      <div className="card p-6">
        <h2 className="mb-4 text-lg font-bold">Tickets sold per day (last 30 days)</h2>
        <div className="h-64">
          <ResponsiveContainer width="100%" height="100%">
            <BarChart data={chartData} margin={{ top: 4, right: 8, left: -16, bottom: 0 }}>
              <CartesianGrid strokeDasharray="3 3" vertical={false} stroke="#e2e8f0" />
              <XAxis dataKey="day" tick={{ fontSize: 11 }} interval={4} />
              <YAxis allowDecimals={false} tick={{ fontSize: 11 }} />
              <Tooltip
                formatter={(value, name) => (name === 'tickets' ? [value, 'Tickets'] : [formatLkr(Number(value)), 'Revenue'])}
                cursor={{ fill: '#eef2ff' }}
              />
              <Bar dataKey="tickets" fill="#4f46e5" radius={[4, 4, 0, 0]} />
            </BarChart>
          </ResponsiveContainer>
        </div>
      </div>

      <div className="card overflow-x-auto p-6">
        <h2 className="mb-3 text-lg font-bold">By ticket type</h2>
        <table className="w-full text-left text-sm">
          <thead className="text-xs uppercase text-slate-500">
            <tr>
              <th className="py-2">Type</th>
              <th>Price</th>
              <th className="text-right">Sold</th>
              <th className="text-right">Held</th>
              <th className="text-right">Left</th>
              <th className="text-right">Revenue</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-slate-100">
            {s.ticketTypes.map((t) => (
              <tr key={t.id}>
                <td className="py-2 font-semibold">{t.name}</td>
                <td>{formatLkr(t.priceLkr)}</td>
                <td className="text-right tabular-nums">{t.sold}</td>
                <td className="text-right tabular-nums">{t.held}</td>
                <td className="text-right tabular-nums">
                  {t.available}/{t.capacity}
                </td>
                <td className="text-right tabular-nums">{formatLkr(t.revenueLkr)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}

function StatCard({ label, value, hint }: { label: string; value: string; hint: string }) {
  return (
    <div className="card p-4">
      <p className="text-xs font-semibold uppercase tracking-wide text-slate-500">{label}</p>
      <p className="mt-1 text-2xl font-extrabold tabular-nums text-slate-900">{value}</p>
      <p className="text-xs text-slate-500">{hint}</p>
    </div>
  )
}

const PAGE_SIZE = 10

/** Searchable, paged list of ticket holders + CSV download. */
export function AttendeesPanel({ eventId, eventTitle }: { eventId: string; eventTitle: string }) {
  const [page, setPage] = useState(1)
  const [searchText, setSearchText] = useState('')
  const [search, setSearch] = useState('')

  const attendees = useQuery({
    queryKey: ['attendees', eventId, search, page],
    queryFn: () =>
      api<PagedResult<Attendee>>(`/api/organizer/events/${eventId}/attendees?search=${encodeURIComponent(search)}&page=${page}&pageSize=${PAGE_SIZE}`),
    placeholderData: keepPreviousData,
  })

  // The CSV endpoint needs the access token, so a plain <a href> won't work.
  // Download it with fetch, then "click" a temporary link to save the file.
  const download = useMutation({
    mutationFn: async () => {
      const blob = await apiBlob(`/api/organizer/events/${eventId}/attendees.csv`)
      const url = URL.createObjectURL(blob)
      const link = document.createElement('a')
      link.href = url
      link.download = `${eventTitle.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '') || 'event'}-attendees.csv`
      link.click()
      URL.revokeObjectURL(url)
    },
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    setPage(1)
    setSearch(searchText.trim())
  }

  const data = attendees.data

  return (
    <div className="card space-y-4 p-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 className="text-lg font-bold">Attendees {data ? <span className="text-slate-500">({data.totalCount})</span> : null}</h2>
        <div className="flex flex-wrap gap-2">
          <form onSubmit={submit} className="flex gap-2">
            <input className="input w-56" placeholder="Search name or email" value={searchText} onChange={(e) => setSearchText(e.target.value)} aria-label="Search attendees" />
            <button type="submit" className="btn-secondary">
              Search
            </button>
          </form>
          <button type="button" className="btn-primary" onClick={() => download.mutate()} disabled={download.isPending}>
            {download.isPending ? 'Preparing…' : 'Download CSV'}
          </button>
        </div>
      </div>
      {download.error instanceof ApiError && <Alert>{download.error.message}</Alert>}

      {data && data.items.length === 0 ? (
        <p className="text-sm text-slate-600">{search ? 'Nobody matches that search.' : 'No tickets sold yet.'}</p>
      ) : (
        <div className="overflow-x-auto">
          <table className={`w-full text-left text-sm ${attendees.isFetching ? 'opacity-70' : ''}`}>
            <thead className="text-xs uppercase text-slate-500">
              <tr>
                <th className="py-2">Holder</th>
                <th>Email</th>
                <th>Ticket</th>
                <th>Paid</th>
                <th>Checked in</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {data?.items.map((a) => (
                <tr key={a.ticketId}>
                  <td className="py-2 font-semibold">{a.holderName}</td>
                  <td className="text-slate-600">{a.email}</td>
                  <td>{a.ticketType}</td>
                  <td className="text-slate-600">{a.paidAt ? formatDateTime(a.paidAt) : '—'}</td>
                  <td>{a.checkedInAt ? <span className="font-semibold text-emerald-700">{formatDateTime(a.checkedInAt)}</span> : <span className="text-slate-400">Not yet</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {data && data.totalPages > 1 && (
        <div className="flex items-center justify-end gap-3 text-sm">
          <button type="button" className="btn-secondary" disabled={!data.hasPreviousPage} onClick={() => setPage((p) => p - 1)}>
            ← Previous
          </button>
          <span>
            Page {data.page} of {data.totalPages}
          </span>
          <button type="button" className="btn-secondary" disabled={!data.hasNextPage} onClick={() => setPage((p) => p + 1)}>
            Next →
          </button>
        </div>
      )}
    </div>
  )
}
