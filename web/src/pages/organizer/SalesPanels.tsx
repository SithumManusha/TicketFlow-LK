import { keepPreviousData, useMutation, useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { Bar, BarChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { api, apiBlob, ApiError } from '../../api/client'
import type { Attendee, EventStats, PagedResult } from '../../api/types'
import { Alert, Spinner } from '../../components/ui'
import { formatDateTime, formatLkr } from '../../lib/format'

/** Stat cards, a sales-per-day chart (last 30 days) and the per-ticket-type breakdown. */
export function SalesPanel({ eventId }: { eventId: string }) {
  const { t, i18n } = useTranslation()
  const stats = useQuery({
    queryKey: ['event-stats', eventId],
    queryFn: () => api<EventStats>(`/api/organizer/events/${eventId}/stats`),
    refetchInterval: 30_000, // keep the numbers fresh while the page is open
  })

  if (stats.isLoading) return <Spinner label={t('sales.loading')} />
  if (!stats.data) return <Alert>{t('sales.loadFailed')}</Alert>
  const s = stats.data

  // Recharts wants an array of plain objects; show dates as "12 Dec".
  const chartData = s.salesPerDay.map((d) => ({
    day: new Date(`${d.date}T00:00:00`).toLocaleDateString(i18n.language === 'en' ? 'en-GB' : `${i18n.language}-LK`, { day: 'numeric', month: 'short' }),
    tickets: d.tickets,
    revenue: d.revenueLkr,
  }))

  return (
    <div className="space-y-6">
      <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <StatCard label={t('sales.ticketsSold')} value={`${s.ticketsSold} / ${s.capacity}`} hint={t('sales.heldInCheckout', { count: s.ticketsHeld })} />
        <StatCard label={t('sales.revenue')} value={formatLkr(s.revenueLkr)} hint={t('sales.paidOnly')} />
        <StatCard label={t('sales.checkedIn')} value={String(s.checkedIn)} hint={s.ticketsSold > 0 ? t('sales.percentOfSold', { percent: Math.round((s.checkedIn / s.ticketsSold) * 100) }) : '—'} />
        <StatCard label={t('sales.seatsLeft')} value={String(s.available)} hint={t('sales.percentOfCapacity', { percent: Math.round((s.available / Math.max(1, s.capacity)) * 100) })} />
      </div>

      <div className="card p-6">
        <h2 className="mb-4 text-lg font-bold">{t('sales.perDay')}</h2>
        <div className="h-64">
          <ResponsiveContainer width="100%" height="100%">
            <BarChart data={chartData} margin={{ top: 4, right: 8, left: -16, bottom: 0 }}>
              <CartesianGrid strokeDasharray="3 3" vertical={false} stroke="#e2e8f0" />
              <XAxis dataKey="day" tick={{ fontSize: 11 }} interval={4} />
              <YAxis allowDecimals={false} tick={{ fontSize: 11 }} />
              <Tooltip
                formatter={(value, name) => (name === 'tickets' ? [value, t('eventDetail.tickets')] : [formatLkr(Number(value)), t('sales.revenue')])}
                cursor={{ fill: '#eef2ff' }}
              />
              <Bar dataKey="tickets" fill="#4f46e5" radius={[4, 4, 0, 0]} />
            </BarChart>
          </ResponsiveContainer>
        </div>
      </div>

      <div className="card overflow-x-auto p-6">
        <h2 className="mb-3 text-lg font-bold">{t('sales.byType')}</h2>
        <table className="w-full text-left text-sm">
          <thead className="text-xs uppercase text-ink-subtle">
            <tr>
              <th className="py-2">{t('sales.type')}</th>
              <th>{t('sales.price')}</th>
              <th className="text-right">{t('sales.sold')}</th>
              <th className="text-right">{t('sales.held')}</th>
              <th className="text-right">{t('sales.left')}</th>
              <th className="text-right">{t('sales.revenue')}</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-line">
            {s.ticketTypes.map((tt) => (
              <tr key={tt.id}>
                <td className="py-2 font-semibold">{tt.name}</td>
                <td>{formatLkr(tt.priceLkr)}</td>
                <td className="text-right tabular-nums">{tt.sold}</td>
                <td className="text-right tabular-nums">{tt.held}</td>
                <td className="text-right tabular-nums">
                  {tt.available}/{tt.capacity}
                </td>
                <td className="text-right tabular-nums">{formatLkr(tt.revenueLkr)}</td>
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
      <p className="text-xs font-semibold uppercase tracking-wide text-ink-subtle">{label}</p>
      <p className="mt-1 text-2xl font-extrabold tabular-nums text-ink">{value}</p>
      <p className="text-xs text-ink-subtle">{hint}</p>
    </div>
  )
}

const PAGE_SIZE = 10

/** Searchable, paged list of ticket holders + CSV download. */
export function AttendeesPanel({ eventId, eventTitle }: { eventId: string; eventTitle: string }) {
  const [page, setPage] = useState(1)
  const [searchText, setSearchText] = useState('')
  const [search, setSearch] = useState('')
  const { t } = useTranslation()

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
        <h2 className="text-lg font-bold">{t('sales.attendees')} {data ? <span className="text-ink-subtle">({data.totalCount})</span> : null}</h2>
        <div className="flex flex-wrap gap-2">
          <form onSubmit={submit} className="flex gap-2">
            <input className="input w-56" placeholder={t('sales.searchPlaceholder')} value={searchText} onChange={(e) => setSearchText(e.target.value)} aria-label={t('sales.searchLabel')} />
            <button type="submit" className="btn-secondary">
              {t('home.search')}
            </button>
          </form>
          <button type="button" className="btn-primary" onClick={() => download.mutate()} disabled={download.isPending}>
            {download.isPending ? t('sales.preparing') : t('sales.downloadCsv')}
          </button>
        </div>
      </div>
      {download.error instanceof ApiError && <Alert>{download.error.message}</Alert>}

      {data && data.items.length === 0 ? (
        <p className="text-sm text-ink-muted">{search ? t('sales.noMatch') : t('sales.noneSold')}</p>
      ) : (
        <div className="overflow-x-auto">
          <table className={`w-full text-left text-sm ${attendees.isFetching ? 'opacity-70' : ''}`}>
            <thead className="text-xs uppercase text-ink-subtle">
              <tr>
                <th className="py-2">{t('sales.holder')}</th>
                <th>{t('form.email')}</th>
                <th>{t('sales.ticket')}</th>
                <th>{t('status.Paid')}</th>
                <th>{t('sales.checkedIn')}</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-line">
              {data?.items.map((a) => (
                <tr key={a.ticketId}>
                  <td className="py-2 font-semibold">{a.holderName}</td>
                  <td className="text-ink-muted">{a.email}</td>
                  <td>{a.ticketType}</td>
                  <td className="text-ink-muted">{a.paidAt ? formatDateTime(a.paidAt) : '—'}</td>
                  <td>{a.checkedInAt ? <span className="font-semibold text-lagoon-700">{formatDateTime(a.checkedInAt)}</span> : <span className="text-ink-subtle">{t('sales.notYet')}</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {data && data.totalPages > 1 && (
        <div className="flex items-center justify-end gap-3 text-sm">
          <button type="button" className="btn-secondary" disabled={!data.hasPreviousPage} onClick={() => setPage((p) => p - 1)}>
            ← {t('home.previous')}
          </button>
          <span>
            {t('home.pageOf', { page: data.page, total: data.totalPages })}
          </span>
          <button type="button" className="btn-secondary" disabled={!data.hasNextPage} onClick={() => setPage((p) => p + 1)}>
            {t('home.next')} →
          </button>
        </div>
      )}
    </div>
  )
}
