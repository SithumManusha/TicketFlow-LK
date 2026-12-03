// Small display helpers shared by many pages.
//
// They follow the language chosen in the switcher (see i18n/index.ts):
//   English  "LKR 2,500.00"   "Sat, 19 Dec 2026, 19:00"
//   Sinhala  "රු. 2,500.00"   "2026 දෙසැ 19, සෙන, 19.00"
//   Tamil    "Rs. 2,500.00"   "சனி, 19 டிச., 2026, 19:00"
// The browser's built-in Intl API knows these formats; we only pass the right locale.

import i18n from '../i18n'

/** Locale for numbers/money: Sri Lankan variants of each language. */
function numberLocale() {
  return { si: 'si-LK', ta: 'ta-LK' }[i18n.language] ?? 'en-LK'
}

/** Locale for dates: en-GB gives the familiar "19 Dec 2026" order for English. */
function dateLocale() {
  return { si: 'si-LK', ta: 'ta-LK' }[i18n.language] ?? 'en-GB'
}

/** Money in Sri Lankan rupees, e.g. "LKR 2,500.00". */
export function formatLkr(amount: number) {
  return new Intl.NumberFormat(numberLocale(), { style: 'currency', currency: 'LKR', minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(amount)
}

/** A plain number with thousands separators ("1,250"). */
export function formatNumber(value: number) {
  return value.toLocaleString(numberLocale())
}

/** Dates in Sri Lanka time (the API stores UTC), e.g. "Sat, 19 Dec 2026, 19:00". */
export function formatDateTime(iso: string) {
  return new Date(iso).toLocaleString(dateLocale(), {
    weekday: 'short',
    day: 'numeric',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    timeZone: 'Asia/Colombo',
  })
}

/** Just the time in Sri Lanka, e.g. "19:00". */
export function formatTime(iso: string) {
  return new Date(iso).toLocaleTimeString(dateLocale(), { hour: '2-digit', minute: '2-digit', timeZone: 'Asia/Colombo' })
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
  const locale = dateLocale()
  const part = (opts: Intl.DateTimeFormatOptions) => d.toLocaleString(locale, { ...opts, timeZone: 'Asia/Colombo' })
  return {
    month: part({ month: 'short' }).toLocaleUpperCase(locale),
    day: part({ day: 'numeric' }),
    weekday: part({ weekday: 'short' }),
    time: part({ hour: '2-digit', minute: '2-digit' }),
  }
}
