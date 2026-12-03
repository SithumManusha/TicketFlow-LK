import { useCallback, useMemo, useRef, useState, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { ToastContext, type Toast, type ToastKind } from './toast'

const DISMISS_AFTER_MS = 4000

/**
 * Small pop-up messages in the corner. aria-live="polite" makes screen readers
 * read them out without interrupting what the user is doing.
 */
export function ToastProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<Toast[]>([])
  const { t: translate } = useTranslation()
  const nextId = useRef(1)

  const dismiss = useCallback((id: number) => setToasts((all) => all.filter((t) => t.id !== id)), [])

  const show = useCallback(
    (message: string, kind: ToastKind = 'info') => {
      const id = nextId.current++
      setToasts((all) => [...all.slice(-3), { id, kind, message }]) // at most 4 on screen
      window.setTimeout(() => dismiss(id), DISMISS_AFTER_MS)
    },
    [dismiss],
  )

  const api = useMemo(
    () => ({ show, success: (m: string) => show(m, 'success'), error: (m: string) => show(m, 'error') }),
    [show],
  )

  const styles: Record<ToastKind, string> = {
    success: 'border-lagoon-500/40 bg-lagoon-50 text-lagoon-900 dark:bg-lagoon-900/80 dark:text-lagoon-50',
    error: 'border-rose-500/40 bg-rose-50 text-rose-900 dark:bg-rose-950/90 dark:text-rose-50',
    info: 'border-line bg-surface text-ink',
  }
  const icons: Record<ToastKind, string> = { success: '✓', error: '!', info: 'i' }

  return (
    <ToastContext.Provider value={api}>
      {children}
      <div aria-live="polite" className="pointer-events-none fixed inset-x-0 bottom-20 z-[60] flex flex-col items-center gap-2 px-4 md:bottom-6 md:items-end">
        {toasts.map((t) => (
          <div
            key={t.id}
            role="status"
            className={`pointer-events-auto flex w-full max-w-sm items-start gap-3 rounded-xl border px-4 py-3 text-sm font-medium shadow-lg backdrop-blur [animation:toast-in_200ms_ease-out] ${styles[t.kind]}`}
          >
            <span aria-hidden className="mt-0.5 flex h-5 w-5 shrink-0 items-center justify-center rounded-full bg-current/10 text-xs font-bold">
              {icons[t.kind]}
            </span>
            <span className="flex-1">{t.message}</span>
            <button type="button" onClick={() => dismiss(t.id)} className="opacity-60 hover:opacity-100" aria-label={translate('scan.dismiss')}>
              ✕
            </button>
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  )
}
