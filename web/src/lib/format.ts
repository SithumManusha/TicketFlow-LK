// Small display helpers shared by many pages.

/** "LKR 2,500.00" */
export function formatLkr(amount: number) {
  return `LKR ${amount.toLocaleString('en-LK', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`
}

/** Dates in Sri Lanka time (the API stores UTC), e.g. "Sat, 19 Dec 2026, 19:00". */
export function formatDateTime(iso: string) {
  return new Date(iso).toLocaleString('en-GB', {
    weekday: 'short',
    day: 'numeric',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    timeZone: 'Asia/Colombo',
  })
}

/**
 * <input type="datetime-local"> works with LOCAL time without a zone ("2027-01-10T19:00").
 * The API wants UTC. These two convert between them using the browser's time zone.
 */
export function toLocalInputValue(iso: string) {
  const d = new Date(iso)
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`
}

export function fromLocalInputValue(value: string) {
  return value ? new Date(value).toISOString() : ''
}

/** "09:41" countdown text from a number of seconds. */
export function formatCountdown(totalSeconds: number) {
  const s = Math.max(0, Math.floor(totalSeconds))
  return `${String(Math.floor(s / 60)).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}`
}

/** Date parts in Sri Lanka time for the little calendar block ("DEC" / "19" / "Sat"). */
export function dateParts(iso: string) {
  const d = new Date(iso)
  const part = (opts: Intl.DateTimeFormatOptions) => d.toLocaleString('en-GB', { ...opts, timeZone: 'Asia/Colombo' })
  return { month: part({ month: 'short' }).toUpperCase(), day: part({ day: 'numeric' }), weekday: part({ weekday: 'short' }), time: part({ hour: '2-digit', minute: '2-digit' }) }
}
