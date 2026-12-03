# Offline gate scanner

Venues in Sri Lanka often have weak mobile signal at the gate, exactly when hundreds of
people arrive at once. The scanner page (`/scan`) keeps working with **no connection**.

## How it works

```
 online                                   offline                          back online
 ──────                                   ───────                          ───────────
 GET /api/checkin/events/{id}/manifest    scan QR → SHA-256(code)          POST /api/checkin/sync
   (ETag / If-None-Match → 304)           look up hash in IndexedDB          {eventId, items:[{qrPayload,
 save in IndexedDB                        Valid?  → mark used on device        scannedAt, deviceId}]}
                                                    + add to upload queue    ← per item: Accepted /
                                          Used?   → "already used"             AlreadySynced / Conflict /
                                          unknown → "not on the list"          Rejected
```

| Piece | Where |
|---|---|
| Manifest endpoint (staff/organizer/admin of the event only, ETag) | `CheckInController.Manifest`, `OfflineCheckInService.GetManifestAsync` |
| Sync endpoint | `CheckInController.Sync`, `OfflineCheckInService.SyncAsync` |
| Browser storage (IndexedDB via `idb`): manifest, upload queue, "let in here", conflicts | `web/src/lib/offlineScanner.ts` |
| Online/offline badge, last sync, queue count, conflict list | `web/src/pages/ScanPage.tsx`, `web/src/components/useOfflineScanner.ts` |
| Service worker (Workbox via `vite-plugin-pwa`): the app's own files are cached so `/scan` opens offline | `web/vite.config.ts` |

The manifest has, per ticket: `codeHash` (SHA-256 of the exact QR text), ticket type,
holder **initials** and status. Its `version` is a hash of that content and is sent as
the `ETag`, so checking for changes every 20 seconds costs a `304` with no body.

## Why the signing key stays on the server

Online, a QR code is trusted because its HMAC signature can only be made with the
server's secret key. It would be easy to ship that key to the scanner and verify
signatures offline, but then **every scanner phone could mint valid tickets**: a lost
or stolen phone, or a copy of its storage, would let anyone print free tickets for every
event, and the key would have to be rotated (invalidating every ticket sold).

Instead the device only gets **hashes of tickets that really exist**. A hash lets the
device recognise a code it is shown, but you can't turn a hash back into a code, and the
codes contain a 256-bit signature so they can't be guessed. A leaked manifest reveals
how many tickets an event has, the type names and holder initials. Nothing that gets
anyone in.

## Rules when scans are uploaded

* Every uploaded scan is checked again on the server exactly like an online scan
  (signature, event, cancelled/transferred).
* **Idempotent:** the same scan (same device id + same scan time) uploaded twice is
  `AlreadySynced`. A scan leaves the device queue only after the server answered for it,
  so an upload cut off half-way is simply sent again.
* **First scan wins:** if a ticket was scanned more than once, the scan with the
  **earliest device time** becomes the official check-in, whatever order uploads arrive
  in. Every other scan of that ticket comes back as a `Conflict` (with the other scan's
  time and device) and is listed on the scanner so staff can follow up.
* Scan times in the future (wrong device clock) are clamped to the upload time.

## The trade-off: two offline gates

While two gates are **both offline**, neither knows what the other let in. If the same
QR code (e.g. a screenshot shared with a friend) is shown at gate A and gate B, **both
let the person in**. This is unavoidable without a connection; what the system does is:

1. make it visible: the second scan becomes a `Conflict` as soon as either gate syncs,
   with names/initials, ticket type and both times;
2. keep the record honest: the earliest scan counts as the check-in;
3. keep the window small: the scanner uploads every 20 seconds and the moment the
   browser reports it is back online.

A single gate can't be fooled twice: the device remembers every ticket it let in (also
those it scanned online), so a second scan at the same gate says "already used" even
offline. Organizers who need stronger guarantees at a big event can run gates on a
local Wi-Fi network (online mode) and use offline mode only as the fallback.

## Trying it

1. Log in as the organizer (or assigned gate staff), open **Scan**, pick an event. The
   panel shows `Online` and `N tickets` once the manifest is saved.
2. Browser dev tools → Network → **Offline**. The badge turns `Offline`.
3. Type/scan a ticket code: green "Welcome! (offline: will sync later)", queue = 1.
4. Go back online: the queue uploads; any conflicts appear above the camera.
