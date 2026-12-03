import { useCallback, useEffect, useState } from 'react'
import {
  clearConflicts,
  getManifest,
  lastSync,
  listConflicts,
  pendingCount,
  refreshManifest,
  syncQueue,
  type SyncConflict,
} from '../lib/offlineScanner'

const SYNC_EVERY_MS = 20_000

type ScannerStatus = {
  tickets: number | null
  manifestAt: string | null
  lastSyncAt: string | null
  pending: number
  conflicts: SyncConflict[]
}

const empty: ScannerStatus = { tickets: null, manifestAt: null, lastSyncAt: null, pending: 0, conflicts: [] }

/**
 * Online/offline state of the gate scanner for one event: keeps the manifest fresh,
 * uploads queued offline scans when the connection is back (and every 20 s), and
 * exposes the numbers the status panel shows.
 */
export function useOfflineScanner(eventId: string) {
  const [online, setOnline] = useState(() => navigator.onLine)
  const [status, setStatus] = useState<ScannerStatus>(empty)
  const [syncing, setSyncing] = useState(false)

  const refreshStatus = useCallback(async () => {
    if (!eventId) return
    const [manifest, pending, conflicts, synced] = await Promise.all([getManifest(eventId), pendingCount(eventId), listConflicts(eventId), lastSync(eventId)])
    setStatus({ tickets: manifest?.tickets.length ?? null, manifestAt: manifest?.savedAt ?? null, lastSyncAt: synced ?? null, pending, conflicts })
  }, [eventId])

  const syncNow = useCallback(async () => {
    if (!eventId || !navigator.onLine) return
    setSyncing(true)
    try {
      await syncQueue(eventId) // upload first, so the fresh manifest already includes our scans
      await refreshManifest(eventId)
    } catch {
      // Still offline really, or the server is down: try again on the next tick.
    } finally {
      setSyncing(false)
      await refreshStatus()
    }
  }, [eventId, refreshStatus])

  // Browser online/offline events: sync the moment the connection returns.
  useEffect(() => {
    const goOnline = () => {
      setOnline(true)
      void syncNow()
    }
    const goOffline = () => setOnline(false)
    window.addEventListener('online', goOnline)
    window.addEventListener('offline', goOffline)
    return () => {
      window.removeEventListener('online', goOnline)
      window.removeEventListener('offline', goOffline)
    }
  }, [syncNow])

  // New event picked: show what we have, then fetch/upload. Then keep syncing in the background.
  useEffect(() => {
    // (Started from a timer, not directly in the effect: the state updates happen after async work.)
    const first = window.setTimeout(() => void refreshStatus().then(() => syncNow()), 0)
    const timer = window.setInterval(() => void syncNow(), SYNC_EVERY_MS)
    return () => {
      window.clearTimeout(first)
      window.clearInterval(timer)
    }
  }, [refreshStatus, syncNow])

  const dismissConflicts = useCallback(async () => {
    await clearConflicts(eventId)
    await refreshStatus()
  }, [eventId, refreshStatus])

  return { online, syncing, ...status, syncNow, refreshStatus, dismissConflicts }
}
