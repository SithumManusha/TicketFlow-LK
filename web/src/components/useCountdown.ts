import { useEffect, useState } from 'react'

/** Seconds left until `isoTime` (updates every second; never negative). */
export function useCountdown(isoTime: string | undefined) {
  const [now, setNow] = useState(() => Date.now())

  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 1000)
    return () => window.clearInterval(timer)
  }, [])

  if (!isoTime) return 0
  return Math.max(0, Math.floor((new Date(isoTime).getTime() - now) / 1000))
}
