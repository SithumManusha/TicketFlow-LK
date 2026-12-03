// OFFLINE GATE SCANNER (browser side). See docs/offline-scanner.md.
//
// While online, the scanner downloads a "manifest" for its event: the SHA-256 hash of
// every ticket code + ticket type, holder initials and status. It is stored in
// IndexedDB (a database inside the browser that survives reloads and works offline).
//
// Offline, a scanned code is hashed and looked up in the manifest. A known, unused
// ticket is marked used ON THIS DEVICE and the scan is put in a queue. When the
// connection comes back, the queue is uploaded to POST /api/checkin/sync. The server
// decides the final answer ("first scan wins") and reports conflicts: the same ticket
// scanned by two gates that were both offline.
//
// The device never gets the QR signing key, so a lost phone can't be used to make tickets.

import { openDB, type DBSchema, type IDBPDatabase } from 'idb'
import { api, apiIfChanged } from '../api/client'
import type { CheckInResponse } from '../api/types'

export type ManifestTicket = {
  codeHash: string
  ticketType: string
  holderInitials: string
  status: 'Valid' | 'Used' | 'Cancelled' | 'Transferred'
}

type SavedManifest = { eventId: string; version: string; etag: string | null; savedAt: string; tickets: ManifestTicket[] }

type QueuedScan = { id?: number; eventId: string; qrPayload: string; scannedAt: string; deviceId: string }

export type SyncConflict = {
  id?: number
  eventId: string
  ticketType: string | null
  holderName: string | null
  message: string
  thisScanWon: boolean | null
  reportedAt: string
}

type SyncItemResult = {
  index: number
  result: 'Accepted' | 'AlreadySynced' | 'Conflict' | 'Rejected'
  message: string
  ticketType: string | null
  holderName: string | null
  thisScanWon: boolean | null
}

export type SyncResponse = { accepted: number; alreadySynced: number; conflicts: number; rejected: number; items: SyncItemResult[] }

interface ScannerDb extends DBSchema {
  manifests: { key: string; value: SavedManifest }
  queue: { key: number; value: QueuedScan; indexes: { byEvent: string } }
  /** Tickets this device let in (key = eventId|codeHash), so a second offline scan says "already used". */
  usedHere: { key: string; value: { key: string; scannedAt: string } }
  conflicts: { key: number; value: SyncConflict; indexes: { byEvent: string } }
  meta: { key: string; value: string }
}

const MAX_PER_UPLOAD = 500
let dbPromise: Promise<IDBPDatabase<ScannerDb>> | null = null

function db() {
  dbPromise ??= openDB<ScannerDb>('ticketflow-scanner', 1, {
    upgrade(database) {
      database.createObjectStore('manifests', { keyPath: 'eventId' })
      database.createObjectStore('queue', { keyPath: 'id', autoIncrement: true }).createIndex('byEvent', 'eventId')
      database.createObjectStore('usedHere', { keyPath: 'key' })
      database.createObjectStore('conflicts', { keyPath: 'id', autoIncrement: true }).createIndex('byEvent', 'eventId')
      database.createObjectStore('meta')
    },
  })
  return dbPromise
}

/** This scanner's own random id (made once, kept in localStorage). */
export function deviceId(): string {
  const key = 'ticketflow.deviceId'
  let id = localStorage.getItem(key)
  if (!id) {
    id = `scanner-${crypto.randomUUID().slice(0, 8)}`
    localStorage.setItem(key, id)
  }
  return id
}

/** Lower-case hex SHA-256, the same as the server's OfflineCheckInService.Sha256Hex. */
export async function sha256Hex(text: string): Promise<string> {
  const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(text))
  return Array.from(new Uint8Array(digest), (b) => b.toString(16).padStart(2, '0')).join('')
}

// --------------------------------------------------------------------- manifest

/** Download the manifest if it changed (ETag). Returns the saved copy either way. */
export async function refreshManifest(eventId: string): Promise<SavedManifest | undefined> {
  const store = await db()
  const saved = await store.get('manifests', eventId)
  const fresh = await apiIfChanged<{ version: string; tickets: ManifestTicket[] }>(`/api/checkin/events/${eventId}/manifest`, saved?.etag ?? null)
  const now = new Date().toISOString()
  const next: SavedManifest | undefined = fresh
    ? { eventId, version: fresh.data.version, etag: fresh.etag, savedAt: now, tickets: fresh.data.tickets }
    : saved && { ...saved, savedAt: now } // 304: our copy is current, just note that we checked
  if (next) {
    await store.put('manifests', next)
    lookupCache.delete(eventId)
  }
  return next
}

export async function getManifest(eventId: string) {
  return (await db()).get('manifests', eventId)
}

// Hash -> ticket, built once per manifest version (a Map lookup is instant even for 50,000 tickets).
const lookupCache = new Map<string, Map<string, ManifestTicket>>()

async function lookup(eventId: string): Promise<Map<string, ManifestTicket> | null> {
  const cached = lookupCache.get(eventId)
  if (cached) return cached
  const manifest = await getManifest(eventId)
  if (!manifest) return null
  const map = new Map(manifest.tickets.map((t) => [t.codeHash, t]))
  lookupCache.set(eventId, map)
  return map
}

// --------------------------------------------------------------------- scanning

/** Remember that this device let a ticket in (also after ONLINE scans, in case we go offline later). */
export async function rememberUsed(eventId: string, qrPayload: string, scannedAt = new Date().toISOString()) {
  const hash = await sha256Hex(qrPayload.trim())
  await (await db()).put('usedHere', { key: `${eventId}|${hash}`, scannedAt })
}

/** Check a ticket with NO connection, using the saved manifest. */
export async function checkInOffline(eventId: string, qrPayload: string): Promise<CheckInResponse> {
  const code = qrPayload.trim()
  const tickets = await lookup(eventId)
  if (!tickets) {
    return { result: 'Invalid', message: 'No offline ticket list for this event. Connect once to download it.', ticketType: null, holderName: null, usedAt: null }
  }

  const hash = await sha256Hex(code)
  const ticket = tickets.get(hash)
  if (!ticket) {
    return { result: 'Invalid', message: 'Not on this event’s ticket list (offline check).', ticketType: null, holderName: null, usedAt: null }
  }

  const base = { ticketType: ticket.ticketType, holderName: ticket.holderInitials }
  if (ticket.status === 'Transferred') return { ...base, result: 'Invalid', message: 'Ticket was transferred', usedAt: null }
  if (ticket.status === 'Cancelled') return { ...base, result: 'Invalid', message: 'This ticket has been cancelled.', usedAt: null }
  if (ticket.status === 'Used') return { ...base, result: 'AlreadyUsed', message: 'This ticket was already used (offline check).', usedAt: null }

  const store = await db()
  const usedHere = await store.get('usedHere', `${eventId}|${hash}`)
  if (usedHere) {
    return { ...base, result: 'AlreadyUsed', message: 'Already let in at this gate.', usedAt: usedHere.scannedAt }
  }

  // Let them in, remember it, and queue the scan for upload.
  const scannedAt = new Date().toISOString()
  const tx = store.transaction(['usedHere', 'queue'], 'readwrite')
  await tx.objectStore('usedHere').put({ key: `${eventId}|${hash}`, scannedAt })
  await tx.objectStore('queue').add({ eventId, qrPayload: code, scannedAt, deviceId: deviceId() })
  await tx.done
  return { ...base, result: 'Valid', message: 'Welcome! (offline: will sync later)', usedAt: scannedAt }
}

// --------------------------------------------------------------------- sync

export async function pendingCount(eventId: string) {
  return (await db()).countFromIndex('queue', 'byEvent', eventId)
}

export async function listConflicts(eventId: string) {
  return (await db()).getAllFromIndex('conflicts', 'byEvent', eventId)
}

export async function clearConflicts(eventId: string) {
  const store = await db()
  const keys = await store.getAllKeysFromIndex('conflicts', 'byEvent', eventId)
  await Promise.all(keys.map((k) => store.delete('conflicts', k)))
}

export async function lastSync(eventId: string) {
  return (await db()).get('meta', `lastSync|${eventId}`)
}

/**
 * Upload queued scans (in chunks). A scan leaves the queue only after the server
 * answered for it, so a dropped connection mid-upload just means it is sent again
 * later, which the server treats as "AlreadySynced".
 */
export async function syncQueue(eventId: string): Promise<{ uploaded: number; conflicts: number }> {
  const store = await db()
  let uploaded = 0
  let conflicts = 0
  for (;;) {
    const batch = (await store.getAllFromIndex('queue', 'byEvent', eventId)).slice(0, MAX_PER_UPLOAD)
    if (batch.length === 0) break

    const response = await api<SyncResponse>('/api/checkin/sync', {
      method: 'POST',
      body: { eventId, items: batch.map(({ qrPayload, scannedAt, deviceId: device }) => ({ qrPayload, scannedAt, deviceId: device })) },
    })

    const tx = store.transaction(['queue', 'conflicts'], 'readwrite')
    for (const item of response.items) {
      if (item.result === 'Conflict' || item.result === 'Rejected') {
        conflicts++
        await tx.objectStore('conflicts').add({
          eventId,
          ticketType: item.ticketType,
          holderName: item.holderName,
          message: item.result === 'Rejected' ? `Rejected by server: ${item.message}` : item.message,
          thisScanWon: item.thisScanWon,
          reportedAt: new Date().toISOString(),
        })
      }
      await tx.objectStore('queue').delete(batch[item.index].id!)
    }
    await tx.done
    uploaded += batch.length
  }

  await store.put('meta', new Date().toISOString(), `lastSync|${eventId}`)
  return { uploaded, conflicts }
}
