import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Trans, useTranslation } from 'react-i18next'
import { Link, useSearchParams } from 'react-router'
import { api } from '../api/client'
import type { Category, EventSummary, PagedResult } from '../api/types'
import { EventCard, EventCardSkeleton, EventImage } from '../components/EventCard'
import { Alert, EmptyState } from '../components/ui'
import { dateParts, formatLkr } from '../lib/format'

const CITIES = ['Colombo', 'Kandy', 'Galle', 'Jaffna', 'Negombo', 'Matara', 'Kurunegala', 'Anuradhapura']
const PAGE_SIZE = 9
const CATEGORY_ICONS: Record<string, string> = { Music: '🎷', Theatre: '🎭', Sports: '🏏', Workshop: '🛠️', Campus: '🎓' }

/**
 * The home page: a hero with search, category chips, featured events and the
 * full list with filters. All filters live in the URL (?search=jazz&city=Kandy&page=2)
 * so a filtered page can be bookmarked or shared, and Back works as expected.
 */
export function HomePage() {
  const [params, setParams] = useSearchParams()
  const { t } = useTranslation()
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

  const hasFilters = ['search', 'city', 'categoryId', 'from', 'to'].some((k) => params.get(k))

  // Featured = the next 2 events coming up (only on the unfiltered first page).
  const featured = useQuery({
    queryKey: ['events', 'featured'],
    queryFn: () => api<PagedResult<EventSummary>>('/api/events?page=1&pageSize=2', { auth: false }),
    enabled: !hasFilters && page === 1,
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
    document.getElementById('all-events')?.scrollIntoView({ behavior: 'smooth' })
  }

  const goToPage = (target: number) => {
    const next = new URLSearchParams(params)
    next.set('page', String(target))
    setParams(next)
    document.getElementById('all-events')?.scrollIntoView({ behavior: 'smooth' })
  }

  const activeCategory = params.get('categoryId') ?? ''

  return (
    <div className="space-y-10">
      {/* ---------- Hero ---------- */}
      <section className="relative -mx-4 overflow-hidden px-4 py-10 sm:mx-0 sm:rounded-3xl sm:px-10 sm:py-14" style={{ background: 'linear-gradient(120deg, #410819 0%, #a31a43 55%, #dd6b02 120%)' }}>
        <HeroPattern />
        <div className="relative max-w-2xl">
          <p className="mb-3 inline-flex items-center gap-2 rounded-full bg-white/15 px-3 py-1 text-xs font-semibold uppercase tracking-wider text-saffron-100 backdrop-blur">
            <span aria-hidden>✦</span> {t('home.kicker')}
          </p>
          <h1 className="font-display text-4xl font-extrabold leading-[1.05] text-white sm:text-6xl">
            <Trans i18nKey="home.headline" components={{ accent: <span className="text-saffron-300" /> }} />
          </h1>
          <p className="mt-4 max-w-lg text-base text-white/80 sm:text-lg">{t('home.tagline')}</p>
          <form onSubmit={submitSearch} role="search" className="mt-7 flex max-w-xl gap-2 rounded-2xl bg-white p-1.5 shadow-2xl shadow-black/20 dark:bg-surface">
            <label htmlFor="hero-search" className="sr-only">
              {t('home.searchLabel')}
            </label>
            <input
              id="hero-search"
              className="w-full rounded-xl bg-transparent px-3 text-ink placeholder:text-ink-subtle focus:outline-none"
              placeholder={t('home.searchPlaceholder')}
              value={searchText}
              onChange={(e) => setSearchText(e.target.value)}
            />
            <button type="submit" className="btn-primary shrink-0">
              {t('home.search')}
            </button>
          </form>
        </div>
      </section>

      {/* ---------- Category chips ---------- */}
      <section aria-label={t('home.categories')} className="-mx-4 overflow-x-auto px-4 sm:mx-0 sm:px-0">
        <div className="flex gap-2 pb-1">
          <Chip active={!activeCategory} onClick={() => setFilter('categoryId', '')}>
            ✨ {t('home.all')}
          </Chip>
          {categories.data?.map((c) => (
            <Chip key={c.id} active={activeCategory === String(c.id)} onClick={() => setFilter('categoryId', activeCategory === String(c.id) ? '' : String(c.id))}>
              {CATEGORY_ICONS[c.name] ?? '🎫'} {t(`categories.${c.name}`, { defaultValue: c.name })}
            </Chip>
          ))}
        </div>
      </section>

      {/* ---------- Featured ---------- */}
      {!hasFilters && page === 1 && (featured.data?.items.length ?? 0) > 0 && (
        <section aria-labelledby="featured-title">
          <h2 id="featured-title" className="mb-4 text-2xl font-bold text-ink">
            {t('home.comingUp')}
          </h2>
          <div className="grid gap-5 md:grid-cols-2">
            {featured.data!.items.map((e) => (
              <FeaturedCard key={e.id} event={e} />
            ))}
          </div>
        </section>
      )}

      {/* ---------- All events + filters ---------- */}
      <section id="all-events" aria-labelledby="all-title" className="scroll-mt-20">
        <div className="mb-4 flex flex-wrap items-end justify-between gap-3">
          <h2 id="all-title" className="text-2xl font-bold text-ink">
            {hasFilters ? t('home.searchResults') : t('home.allEvents')}
            {events.data && <span className="ml-2 align-middle text-base font-medium text-ink-subtle">({events.data.totalCount})</span>}
          </h2>
          {hasFilters && (
            <button
              type="button"
              className="btn-ghost px-3 py-1.5"
              onClick={() => {
                setSearchText('')
                setParams(new URLSearchParams())
              }}
            >
              ✕ {t('home.clearFilters')}
            </button>
          )}
        </div>

        <div className="mb-6 grid grid-cols-2 gap-3 md:grid-cols-4">
          <select className="input" value={params.get('city') ?? ''} onChange={(e) => setFilter('city', e.target.value)} aria-label={t('home.city')}>
            <option value="">📍 {t('home.allCities')}</option>
            {CITIES.map((c) => (
              <option key={c} value={c}>
                {t(`cities.${c}`, { defaultValue: c })}
              </option>
            ))}
          </select>
          <select className="input" value={activeCategory} onChange={(e) => setFilter('categoryId', e.target.value)} aria-label={t('home.category')}>
            <option value="">{t('home.allCategories')}</option>
            {categories.data?.map((c) => (
              <option key={c.id} value={c.id}>
                {t(`categories.${c.name}`, { defaultValue: c.name })}
              </option>
            ))}
          </select>
          <input type="date" className="input" value={params.get('from') ?? ''} onChange={(e) => setFilter('from', e.target.value)} aria-label={t('home.fromDate')} />
          <input type="date" className="input" value={params.get('to') ?? ''} onChange={(e) => setFilter('to', e.target.value)} aria-label={t('home.toDate')} />
        </div>

        {events.isError && <Alert>{t('home.loadFailed')}</Alert>}

        {events.isLoading && (
          <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
            {Array.from({ length: 6 }, (_, i) => (
              <EventCardSkeleton key={i} />
            ))}
          </div>
        )}

        {events.data &&
          (events.data.items.length === 0 ? (
            <EmptyState icon="🔍" title={t('home.noMatch')} action={<button type="button" className="btn-secondary" onClick={() => setParams(new URLSearchParams())}>{t('home.showAll')}</button>}>
              {t('home.tryAnother')}
            </EmptyState>
          ) : (
            <div className={`grid gap-5 transition-opacity sm:grid-cols-2 lg:grid-cols-3 ${events.isFetching ? 'opacity-70' : ''}`}>
              {events.data.items.map((event) => (
                <EventCard key={event.id} event={event} />
              ))}
            </div>
          ))}

        {events.data && events.data.totalPages > 1 && (
          <nav aria-label={t('home.pages')} className="mt-8 flex items-center justify-center gap-3">
            <button type="button" className="btn-secondary" disabled={!events.data.hasPreviousPage} onClick={() => goToPage(page - 1)}>
              ← {t('home.previous')}
            </button>
            <span className="text-sm text-ink-muted">
              {t('home.pageOf', { page: events.data.page, total: events.data.totalPages })}
            </span>
            <button type="button" className="btn-secondary" disabled={!events.data.hasNextPage} onClick={() => goToPage(page + 1)}>
              {t('home.next')} →
            </button>
          </nav>
        )}
      </section>
    </div>
  )
}

function Chip({ active, onClick, children }: { active: boolean; onClick: () => void; children: React.ReactNode }) {
  return (
    <button
      type="button"
      aria-pressed={active}
      onClick={onClick}
      className={`shrink-0 rounded-full border px-4 py-2 text-sm font-semibold transition ${
        active ? 'border-brand-600 bg-brand-600 text-white shadow-sm' : 'border-line bg-surface text-ink-muted hover:border-brand-300 hover:text-ink'
      }`}
    >
      {children}
    </button>
  )
}

/** A wide card with the cover as background, used for the featured row. */
function FeaturedCard({ event }: { event: EventSummary }) {
  const d = dateParts(event.startsAt)
  const { t } = useTranslation()
  return (
    <Link to={`/events/${event.id}`} className="group relative block overflow-hidden rounded-3xl shadow-lg">
      <EventImage imageUrl={event.imageUrl} title={event.title} colorKey={event.id} />
      <div className="absolute inset-0 bg-gradient-to-t from-black/85 via-black/30 to-transparent" />
      <div className="absolute inset-x-0 bottom-0 p-5 text-white sm:p-6">
        <p className="text-xs font-semibold uppercase tracking-wider text-saffron-200">
          {d.weekday} {d.day} {d.month} · {t(`cities.${event.city}`, { defaultValue: event.city })}
        </p>
        <h3 className="mt-1 font-display text-2xl font-extrabold leading-tight sm:text-3xl">{event.title}</h3>
        {event.minPriceLkr !== null && <p className="mt-1 text-sm text-white/80">{t('events.from')} {formatLkr(event.minPriceLkr)}</p>}
      </div>
    </Link>
  )
}

/** Soft "lantern" circles in the hero background (pure CSS, decorative). */
function HeroPattern() {
  return (
    <svg aria-hidden className="pointer-events-none absolute -right-20 -top-10 h-[130%] opacity-30" viewBox="0 0 400 400">
      {[0, 1, 2, 3, 4].map((i) => (
        <circle key={i} cx="250" cy="200" r={40 + i * 38} fill="none" stroke="#ffca4a" strokeWidth="2" strokeDasharray={i % 2 ? '4 10' : undefined} />
      ))}
      <path d="M250 120l9 22 22-9-9 22 22 9-22 9 9 22-22-9-9 22-9-22-22 9 9-22-22-9 22-9-9-22 22 9z" fill="#ffb31f" />
    </svg>
  )
}
