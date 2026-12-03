import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { api } from '../api/client'
import type { WaitlistEntry } from '../api/types'
import { useAuth } from '../auth/useAuth'

/** Shared query: my waitlist entries (used by the banner, the event page and My waitlist). */
export function useMyWaitlist() {
  const { user } = useAuth()
  return useQuery({
    queryKey: ['my-waitlist'],
    queryFn: () => api<WaitlistEntry[]>('/api/me/waitlist'),
    enabled: !!user,
    // A slow safety net; the live "WaitlistOffer" message below normally arrives first.
    refetchInterval: 30_000,
  })
}

/** "mm:ss" until a deadline, ticking every second. */
export function useCountdown(deadline: string | null) {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    if (!deadline) return
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [deadline])
  if (!deadline) return null
  const left = Math.max(0, new Date(deadline).getTime() - now)
  const minutes = Math.floor(left / 60_000)
  const seconds = Math.floor((left % 60_000) / 1000)
  return { done: left === 0, text: `${minutes}:${seconds.toString().padStart(2, '0')}` }
}
