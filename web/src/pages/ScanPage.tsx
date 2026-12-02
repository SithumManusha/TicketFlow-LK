import { useMutation, useQuery } from '@tanstack/react-query'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { api, ApiError } from '../api/client'
import type { CheckInResponse, ScannableEvent } from '../api/types'
import { QrCamera } from '../components/QrCamera'
import { Alert, PageTitle, Spinner } from '../components/Ui'
import { beep, vibrate } from '../lib/feedback'
import { formatDateTime } from '../lib/format'

const SHOW_RESULT_MS = 2000
const SAME_CODE_COOLDOWN_MS = 3000
const EVENT_KEY = 'ticketflow.scanEventId'

/**
 * Gate scanner for staff: pick the event, point the camera at a ticket.
 * The result fills the whole screen for 2 seconds:
 *   green = let them in, amber = already used, red = invalid / wrong event / not allowed.
 */
export function ScanPage() {
  const events = useQuery({ queryKey: ['scannable-events'], queryFn: () => api<ScannableEvent[]>('/api/checkin/events') })
  const [eventId, setEventId] = useState(() => localStorage.getItem(EVENT_KEY) ?? '')
  const [result, setResult] = useState<CheckInResponse | null>(null)
  const [manualCode, setManualCode] = useState('')
  const lastScan = useRef<{ code: string; at: number } | null>(null)

  // If the remembered event isn't in the list any more, fall back to the first one.
  const selectedEventId = events.data?.some((e) => e.id === eventId) ? eventId : (events.data?.[0]?.id ?? '')

  const checkIn = useMutation({
    mutationFn: (qrPayload: string) =>
      api<CheckInResponse>('/api/checkin', { method: 'POST', body: { qrPayload, eventId: selectedEventId } }),
    onSuccess: (response) => {
      const ok = response.result === 'Valid'
      beep(ok)
      vibrate(ok)
      setResult(response)
    },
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
      <PageTitle subtitle="Point the camera at the ticket's QR code">Scan tickets</PageTitle>

      {events.data?.length === 0 ? (
        <Alert kind="info">You're not assigned to any upcoming events. Ask the organizer to add you as gate staff.</Alert>
      ) : (
        <>
          <label className="block">
            <span className="mb-1 block text-sm font-medium text-slate-700">Event</span>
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

          <QrCamera onScan={handleCode} paused={checkIn.isPending || result !== null} />

          <form onSubmit={submitManual} className="card space-y-2 p-4">
            <span className="block text-sm font-medium text-slate-700">Camera not working? Type or paste the code:</span>
            <div className="flex gap-2">
              <input className="input font-mono" placeholder="TF1.…" value={manualCode} onChange={(e) => setManualCode(e.target.value)} aria-label="Ticket code" />
              <button type="submit" className="btn-secondary" disabled={checkIn.isPending}>
                Check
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

/** Full-screen colour flash with the result, readable from a distance. */
function ResultOverlay({ result, onClose }: { result: CheckInResponse; onClose: () => void }) {
  const style = {
    Valid: { bg: 'bg-emerald-600', icon: '✓', title: 'Valid' },
    AlreadyUsed: { bg: 'bg-amber-500', icon: '!', title: 'Already used' },
    Invalid: { bg: 'bg-rose-600', icon: '✕', title: 'Invalid ticket' },
    WrongEvent: { bg: 'bg-rose-600', icon: '✕', title: 'Wrong event' },
    NotAllowed: { bg: 'bg-rose-700', icon: '⛔', title: 'Not allowed' },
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
      <span className="max-w-md text-lg opacity-90">{result.message}</span>
    </button>
  )
}
