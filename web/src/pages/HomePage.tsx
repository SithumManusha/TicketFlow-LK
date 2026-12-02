import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { useSearchParams } from 'react-router'
import { api } from '../api/client'
import type { Category, EventSummary, PagedResult } from '../api/types'
import { EventCard } from '../components/EventCard'
import { Alert, PageTitle, Spinner } from '../components/Ui'

const CITIES = ['Colombo', 'Kandy', 'Galle', 'Jaffna', 'Negombo', 'Matara', 'Kurunegala', 'Anuradhapura']
const PAGE_SIZE = 9

/**
 * The public event list with filters. All filters live in the URL
 * (?search=jazz&city=Kandy&page=2) so a filtered page can be bookmarked or shared,
 * and the browser's Back button works as expected.
 */
export function HomePage() {
  const [params, setParams] = useSearchParams()
  const page = Number(params.get('page') ?? '1')

  // The search box is "typed then submitted", so keep its text separately.
  const [searchText, setSearchText] = useState(params.get('search') ?? '')

  const categories = useQuery({
    queryKey: ['categories'],
    queryFn: () => api<Category[]>('/api/categories', { auth: false }),
    staleTime: Infinity, // categories hardly ever change
  })

  // Build the API query string from the URL's filters.
  const apiQuery = new URLSearchParams()
  for (const key of ['search', 'city', 'categoryId']) {
    const value = params.get(key)
    if (value) apiQuery.set(key, value)
  }
  if (params.get('from')) apiQuery.set('from', `${params.get('from')}T00:00:00Z`)
  if (params.get('to')) apiQuery.set('to', `${params.get('to')}T23:59:59Z`)
  apiQuery.set('page', String(page))
  apiQuery.set('pageSize', String(PAGE_SIZE))

  const events = useQuery({
    queryKey: ['events', apiQuery.toString()],
    queryFn: () => api<PagedResult<EventSummary>>(`/api/events?${apiQuery}`, { auth: false }),
    placeholderData: keepPreviousData, // keep showing the old page while the next one loads
  })

  /** Change one filter and go back to page 1. */
  const setFilter = (key: string, value: string) => {
    const next = new URLSearchParams(params)
    if (value) next.set(key, value)
    else next.delete(key)
    next.delete('page')
    setParams(next)
  }

  const submitSearch = (e: FormEvent) => {
    e.preventDefault()
    setFilter('search', searchText.trim())
  }

  const goToPage = (target: number) => {
    const next = new URLSearchParams(params)
    next.set('page', String(target))
    setParams(next)
    window.scrollTo({ top: 0, behavior: 'smooth' })
  }

  const hasFilters = ['search', 'city', 'categoryId', 'from', 'to'].some((k) => params.get(k))

  return (
    <div>
      <PageTitle subtitle="Concerts, matches, workshops and campus nights across Sri Lanka">Find your next event</PageTitle>

      <div className="card mb-6 grid gap-3 p-4 md:grid-cols-6">
        <form onSubmit={submitSearch} className="flex gap-2 md:col-span-2">
          <input
            className="input"
            placeholder="Search title, venue or city"
            value={searchText}
            onChange={(e) => setSearchText(e.target.value)}
            aria-label="Search"
          />
          <button type="submit" className="btn-primary">
            Search
          </button>
        </form>
        <select className="input" value={params.get('city') ?? ''} onChange={(e) => setFilter('city', e.target.value)} aria-label="City">
          <option value="">All cities</option>
          {CITIES.map((c) => (
            <option key={c}>{c}</option>
          ))}
        </select>
        <select
          className="input"
          value={params.get('categoryId') ?? ''}
          onChange={(e) => setFilter('categoryId', e.target.value)}
          aria-label="Category"
        >
          <option value="">All categories</option>
          {categories.data?.map((c) => (
            <option key={c.id} value={c.id}>
              {c.name}
            </option>
          ))}
        </select>
        <input type="date" className="input" value={params.get('from') ?? ''} onChange={(e) => setFilter('from', e.target.value)} aria-label="From date" />
        <input type="date" className="input" value={params.get('to') ?? ''} onChange={(e) => setFilter('to', e.target.value)} aria-label="To date" />
        {hasFilters && (
          <button
            type="button"
            className="text-left text-sm font-semibold text-indigo-700 md:col-span-6"
            onClick={() => {
              setSearchText('')
              setParams(new URLSearchParams())
            }}
          >
            Clear filters
          </button>
        )}
      </div>

      {events.isLoading && <Spinner />}
      {events.isError && <Alert>Couldn't load events. Is the API running on port 5107?</Alert>}

      {events.data && (
        <>
          <p className="mb-3 text-sm text-slate-600">
            {events.data.totalCount} event{events.data.totalCount === 1 ? '' : 's'} found
          </p>
          {events.data.items.length === 0 ? (
            <Alert kind="info">No events match these filters.</Alert>
          ) : (
            <div className={`grid gap-5 sm:grid-cols-2 lg:grid-cols-3 ${events.isFetching ? 'opacity-70' : ''}`}>
              {events.data.items.map((event) => (
                <EventCard key={event.id} event={event} />
              ))}
            </div>
          )}

          {events.data.totalPages > 1 && (
            <div className="mt-8 flex items-center justify-center gap-3">
              <button type="button" className="btn-secondary" disabled={!events.data.hasPreviousPage} onClick={() => goToPage(page - 1)}>
                ← Previous
              </button>
              <span className="text-sm text-slate-600">
                Page {events.data.page} of {events.data.totalPages}
              </span>
              <button type="button" className="btn-secondary" disabled={!events.data.hasNextPage} onClick={() => goToPage(page + 1)}>
                Next →
              </button>
            </div>
          )}
        </>
      )}
    </div>
  )
}
