import { Html5Qrcode } from 'html5-qrcode'
import { useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'

/**
 * Live camera preview that calls onScan(text) whenever it reads a QR code.
 *
 * Browsers only allow the camera on "secure" pages: https://… or http://localhost.
 * Opening the dev server from a phone via http://192.168.x.x will NOT get camera access.
 */
export function QrCamera({ onScan, paused }: { onScan: (text: string) => void; paused: boolean }) {
  const { t } = useTranslation()
  const elementId = 'qr-camera'
  const scanner = useRef<Html5Qrcode | null>(null)
  const [running, setRunning] = useState(false)
  const [error, setError] = useState<string | null>(null)

  // Keep the latest callbacks in refs so the camera doesn't restart on every render.
  const onScanRef = useRef(onScan)
  const pausedRef = useRef(paused)
  useEffect(() => {
    onScanRef.current = onScan
    pausedRef.current = paused
  })

  const start = async () => {
    setError(null)
    if (!window.isSecureContext) {
      setError(t('scan.cameraNeedsHttps'))
      return
    }
    try {
      scanner.current ??= new Html5Qrcode(elementId, false)
      await scanner.current.start(
        { facingMode: 'environment' }, // the back camera on phones
        { fps: 10, qrbox: { width: 240, height: 240 } },
        (text) => {
          if (!pausedRef.current) onScanRef.current(text)
        },
        () => {
          // Called for every frame without a QR code: ignore.
        },
      )
      setRunning(true)
    } catch (err) {
      setError(t('scan.cameraFailed', { reason: err instanceof Error ? err.message : String(err) }))
    }
  }

  const stop = async () => {
    if (scanner.current?.isScanning) {
      await scanner.current.stop()
    }
    setRunning(false)
  }

  // Always release the camera when leaving the page.
  useEffect(
    () => () => {
      if (scanner.current?.isScanning) {
        void scanner.current.stop()
      }
    },
    [],
  )

  return (
    <div className="space-y-3">
      <div id={elementId} className="aspect-square w-full max-w-sm overflow-hidden rounded-xl bg-slate-900" />
      {error && <p className="text-sm text-rose-700">{error}</p>}
      {running ? (
        <button type="button" className="btn-secondary" onClick={stop}>
          {t('scan.stopCamera')}
        </button>
      ) : (
        <button type="button" className="btn-primary" onClick={start}>
          {t('scan.startCamera')}
        </button>
      )}
    </div>
  )
}
