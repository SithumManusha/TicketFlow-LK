import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import type { CheckInCount, EventDetail } from '../api/types'
import { createHub } from '../lib/realtime'

/**
 * Live "N left" on the event page. When anyone reserves, cancels or pays, the API
 * pushes SeatsChanged(eventId, ticketTypeId, available) and we patch the cached
 * event data, so React re-renders the numbers without reloading anything.
 * Returns true while the live connection is up.
 */
export function useLiveSeats(eventId: string | undefined) {
  const queryClient = useQueryClient()
  const [live, setLive] = useState(false)

  useEffect(() => {
    if (!eventId) return
    const hub = createHub('/hubs/events', false)
    let stopped = false

    hub.on('SeatsChanged', (changedEventId: string, ticketTypeId: string, available: number) => {
      if (changedEventId !== eventId) return
      queryClient.setQueryData<EventDetail>(['event', eventId], (old) =>
        old && { ...old, ticketTypes: old.ticketTypes.map((t) => (t.id === ticketTypeId ? { ...t, available } : t)) },
      )
    })

    // After a reconnect we're a new connection: join the event's group again.
    hub.onreconnected(() => void hub.invoke('JoinEvent', eventId))
    hub.onreconnecting(() => setLive(false))
    hub.onclose(() => setLive(false))

    hub
      .start()
      .then(() => hub.invoke('JoinEvent', eventId))
      .then(() => !stopped && setLive(true))
      .catch(() => setLive(false)) // live updates are a bonus; the page works without them

    return () => {
      stopped = true
      void hub.stop()
    }
  }, [eventId, queryClient])

  return live
}

/** Live check-in counter for the organizer's event page (needs the Organizer role). */
export function useLiveCheckIns(eventId: string) {
  const queryClient = useQueryClient()
  const [live, setLive] = useState(false)

  useEffect(() => {
    const hub = createHub('/hubs/checkins', true)
    let stopped = false
    const setCount = (count: number) =>
      queryClient.setQueryData<CheckInCount>(['checkin-count', eventId], (old) => old && { ...old, checkedIn: count })

    hub.on('CheckInCountChanged', (changedEventId: string, count: number) => {
      if (changedEventId === eventId) setCount(count)
    })
    hub.onreconnected(() => void hub.invoke<number>('JoinEvent', eventId).then(setCount))
    hub.onreconnecting(() => setLive(false))
    hub.onclose(() => setLive(false))

    hub
      .start()
      .then(() => hub.invoke<number>('JoinEvent', eventId)) // returns the current count
      .then((count) => {
        if (stopped) return
        setCount(count)
        setLive(true)
      })
      .catch(() => setLive(false))

    return () => {
      stopped = true
      void hub.stop()
    }
  }, [eventId, queryClient])

  return live
}
