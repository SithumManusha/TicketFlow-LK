import { useMutation, useQuery } from '@tanstack/react-query'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { api, ApiError } from '../api/client'
import type { CheckInResponse, ScannableEvent } from '../api/types'
import { QrCamera } from '../components/QrCamera'
import { useOfflineScanner } from '../components/useOfflineScanner'
import { checkInOffline, rememberUsed } from '../lib/offlineScanner'
import { Alert, PageTitle, Spinner } from '../components/ui'
import { beep, vibrate } from '../lib/feedback'
import { translateServerMessage } from '../i18n/serverMessages'
import { formatDateTime, formatTime } from '../lib/format'

const SHOW_RESULT_MS = 2000
const SAME_CODE_COOLDOWN_MS = 3000
const EVENT_KEY = 'ticketflow.scanEventId'
const EVENTS_KEY = 'ticketflow.scanEvents'

/**
 * Gate scanner for staff: pick the event, point the camera at a ticket.
 * The result fills the whole screen for 2 seconds:
 *   green = let them in, amber = already used, red = invalid / wrong event / not allowed.
 */
export function ScanPage() {
  const { t } = useTranslation()
  const events = useQuery({
    queryKey: ['scannable-events'],
    queryFn: async () => {
      const list = await api<ScannableEvent[]>('/api/checkin/events')
      localStorage.setItem(EVENTS_KEY, JSON.stringify(list)) // so the page still works if reopened offline
      return list
    },
    initialData: () => readSavedEvents(),
    initialDataUpdatedAt: 0, // always refetch when online
  })
  const [eventId, setEventId] = useState(() => localStorage.getItem(EVENT_KEY) ?? '')
  const [result, setResult] = useState<CheckInResponse | null>(null)
  const [manualCode, setManualCode] = useState('')
  const lastScan = useRef<{ code: string; at: number } | null>(null)

  // If the remembered event isn't in the list any more, fall back to the first one.
  const selectedEventId = events.data?.some((e) => e.id === eventId) ? eventId : (events.data?.[0]?.id ?? '')
  const scanner = useOfflineScanner(selectedEventId)

  const checkIn = useMutation({
    // React Query normally PAUSES mutations while offline; this one must run anyway.
    networkMode: 'always',
    // Online: the server decides. No connection: check against the saved manifest
    // and queue the scan (see lib/offlineScanner.ts).
    mutationFn: async (qrPayload: string) => {
      if (!navigator.onLine) return checkInOffline(selectedEventId, qrPayload)
      try {
        const response = await api<CheckInResponse>('/api/checkin', { method: 'POST', body: { qrPayload, eventId: selectedEventId } })
        if (response.result === 'Valid') await rememberUsed(selectedEventId, qrPayload)
        return response
      } catch (error) {
        if (error instanceof ApiError) throw error // a real answer from the server
        return checkInOffline(selectedEventId, qrPayload) // the network failed: fall back
      }
    },
    onSuccess: (response) => {
      const ok = response.result === 'Valid'
      beep(ok)
      vibrate(ok)
      setResult(response)
    },
    onSettled: () => void scanner.refreshStatus(),
  })

  // Hide the big result after 2 seconds, ready for the next person.
  useEffect(() => {
    if (!result) return
    const timer = window.setTimeout(() => setResult(null), SHOW_RESULT_MS)
    return () => window.clearTimeout(timer)
  }, [result])

  const handleCode = (code: string) => {
    const now = Date.now()
    // The camera reads the same code many times per second: ignore repeats for 3 s.
    if (lastScan.current && lastScan.current.code === code && now - lastScan.current.at < SAME_CODE_COOLDOWN_MS) return
    lastScan.current = { code, at: now }
    checkIn.mutate(code)
  }

  const submitManual = (e: FormEvent) => {
    e.preventDefault()
    if (manualCode.trim()) {
      lastScan.current = null
      handleCode(manualCode.trim())
      setManualCode('')
    }
  }

  if (events.isLoading) return <Spinner />

  return (
    <div className="mx-auto max-w-xl space-y-5">
      <PageTitle subtitle={t('scan.subtitle')}>{t('scan.title')}</PageTitle>

      {events.data?.length === 0 ? (
        <Alert kind="info">{t('scan.noEvents')}</Alert>
      ) : (
        <>
          <label className="block">
            <span className="mb-1 block text-sm font-medium text-ink-muted">{t('scan.event')}</span>
            <select
              className="input"
              value={selectedEventId}
              onChange={(e) => {
                setEventId(e.target.value)
                localStorage.setItem(EVENT_KEY, e.target.value)
              }}
            >
              {events.data?.map((e) => (
                <option key={e.id} value={e.id}>
                  {e.title} — {formatDateTime(e.startsAt)}
                </option>
              ))}
            </select>
          </label>

          <ScannerStatusPanel scanner={scanner} />

          {scanner.conflicts.length > 0 && (
            <section className="card space-y-3 border-amber-500/50 p-4" aria-label={t('scan.conflictsLabel')}>
              <div className="flex items-center justify-between">
                <h2 className="font-bold text-amber-700 dark:text-amber-300">⚠ {t('scan.conflicts', { count: scanner.conflicts.length })}</h2>
                <button type="button" className="btn-ghost px-3 py-1 text-sm" onClick={() => void scanner.dismissConflicts()}>
                  {t('scan.dismiss')}
                </button>
              </div>
              <p className="text-xs text-ink-muted">{t('scan.conflictsExplain')}</p>
              <ul className="divide-y divide-line text-sm">
                {scanner.conflicts.map((c) => (
                  <li key={c.id} className="py-2">
                    <span className="font-semibold">{c.holderName ?? t('scan.unknown')}</span>
                    {c.ticketType && <span className="text-ink-muted"> · {c.ticketType}</span>}
                    <span className="block text-ink-muted">{translateServerMessage(c.message)}</span>
                  </li>
                ))}
              </ul>
            </section>
          )}

          <QrCamera onScan={handleCode} paused={checkIn.isPending || result !== null} />

          <form onSubmit={submitManual} className="card space-y-2 p-4">
            <span className="block text-sm font-medium text-ink-muted">{t('scan.manualPrompt')}</span>
            <div className="flex gap-2">
              <input className="input font-mono" placeholder="TF1.…" value={manualCode} onChange={(e) => setManualCode(e.target.value)} aria-label={t('scan.ticketCode')} />
              <button type="submit" className="btn-secondary" disabled={checkIn.isPending}>
                {t('scan.check')}
              </button>
            </div>
          </form>

          {checkIn.error instanceof ApiError && <Alert>{checkIn.error.message}</Alert>}

        </>
      )}

      {result && <ResultOverlay result={result} onClose={() => setResult(null)} />}
    </div>
  )
}

function readSavedEvents(): ScannableEvent[] | undefined {
  try {
    const saved = localStorage.getItem(EVENTS_KEY)
    return saved ? (JSON.parse(saved) as ScannableEvent[]) : undefined
  } catch {
    return undefined
  }
}

const timeOf = (iso: string | null) => (iso ? formatTime(iso) : '—')

/** Online/offline badge, offline ticket list, last sync, scans waiting to upload. */
function ScannerStatusPanel({ scanner }: { scanner: ReturnType<typeof useOfflineScanner> }) {
  const { t } = useTranslation()
  return (
    <div className="card grid grid-cols-2 gap-3 p-4 text-sm sm:grid-cols-4" aria-label={t('scan.statusLabel')}>
      <div>
        <span className="block text-xs text-ink-subtle">{t('scan.connection')}</span>
        <span className={`inline-flex items-center gap-1.5 font-bold ${scanner.online ? 'text-lagoon-600 dark:text-lagoon-300' : 'text-amber-600 dark:text-amber-400'}`}>
          <span aria-hidden className={`h-2.5 w-2.5 rounded-full ${scanner.online ? 'bg-lagoon-500' : 'bg-amber-500'}`} />
          {scanner.online ? t('scan.online') : t('scan.offline')}
        </span>
      </div>
      <div>
        <span className="block text-xs text-ink-subtle">{t('scan.offlineList')}</span>
        <span className="font-semibold">{scanner.tickets === null ? t('scan.notDownloaded') : t('scan.ticketsAt', { count: scanner.tickets, time: timeOf(scanner.manifestAt) })}</span>
      </div>
      <div>
        <span className="block text-xs text-ink-subtle">{t('scan.lastSync')}</span>
        <span className="font-semibold">{scanner.syncing ? t('scan.syncing') : timeOf(scanner.lastSyncAt)}</span>
      </div>
      <div className="flex items-end justify-between gap-2">
        <div>
          <span className="block text-xs text-ink-subtle">{t('scan.waitingUpload')}</span>
          <span className={`font-bold ${scanner.pending > 0 ? 'text-amber-600 dark:text-amber-400' : ''}`}>{scanner.pending}</span>
        </div>
        <button type="button" className="btn-secondary px-2.5 py-1 text-xs" disabled={!scanner.online || scanner.syncing} onClick={() => void scanner.syncNow()}>
          {t('scan.sync')}
        </button>
      </div>
    </div>
  )
}

/** Full-screen colour flash with the result, readable from a distance. */
function ResultOverlay({ result, onClose }: { result: CheckInResponse; onClose: () => void }) {
  const { t } = useTranslation()
  const style = {
    Valid: { bg: 'bg-lagoon-600', icon: '✓', title: t('scan.result.Valid') },
    AlreadyUsed: { bg: 'bg-amber-500', icon: '!', title: t('scan.result.AlreadyUsed') },
    Invalid: { bg: 'bg-rose-600', icon: '✕', title: t('scan.result.Invalid') },
    WrongEvent: { bg: 'bg-rose-600', icon: '✕', title: t('scan.result.WrongEvent') },
    NotAllowed: { bg: 'bg-rose-700', icon: '⛔', title: t('scan.result.NotAllowed') },
  }[result.result]

  return (
    <button
      type="button"
      onClick={onClose}
      className={`fixed inset-0 z-50 flex flex-col items-center justify-center gap-3 p-6 text-center text-white ${style.bg}`}
      aria-live="assertive"
    >
      <span className="text-8xl font-black leading-none">{style.icon}</span>
      <span className="text-4xl font-extrabold">{style.title}</span>
      {result.holderName && <span className="text-2xl font-semibold">{result.holderName}</span>}
      {result.ticketType && <span className="text-xl">{result.ticketType}</span>}
      <span className="max-w-md text-lg opacity-90">{translateServerMessage(result.message)}</span>
    </button>
  )
}
