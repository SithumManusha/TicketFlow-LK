import { useEffect, useId, useRef, type ButtonHTMLAttributes, type InputHTMLAttributes, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'

// ---------------------------------------------------------------- Button

type ButtonVariant = 'primary' | 'secondary' | 'ghost' | 'danger'

/** All buttons in the app. `loading` disables it and shows a spinner. */
export function Button({
  variant = 'primary',
  loading = false,
  children,
  className = '',
  ...props
}: { variant?: ButtonVariant; loading?: boolean } & ButtonHTMLAttributes<HTMLButtonElement>) {
  return (
    <button type="button" {...props} disabled={props.disabled || loading} className={`btn-${variant} ${className}`}>
      {loading && <span aria-hidden className="h-4 w-4 animate-spin rounded-full border-2 border-current border-t-transparent" />}
      {children}
    </button>
  )
}

// ---------------------------------------------------------------- Card

export function Card({ children, className = '' }: { children: ReactNode; className?: string }) {
  return <div className={`card ${className}`}>{children}</div>
}

// ---------------------------------------------------------------- Badge

type BadgeTone = 'neutral' | 'brand' | 'success' | 'warning' | 'danger' | 'info'

const badgeTones: Record<BadgeTone, string> = {
  neutral: 'bg-ink/8 text-ink-muted',
  brand: 'bg-brand-600/12 text-brand-700 dark:text-brand-300',
  success: 'bg-lagoon-600/15 text-lagoon-800 dark:text-lagoon-200',
  warning: 'bg-saffron-500/20 text-saffron-800 dark:text-saffron-200',
  danger: 'bg-rose-600/15 text-rose-700 dark:text-rose-300',
  info: 'bg-sky-600/15 text-sky-800 dark:text-sky-200',
}

export function Badge({ tone = 'neutral', children }: { tone?: BadgeTone; children: ReactNode }) {
  return <span className={`inline-flex items-center gap-1 rounded-full px-2.5 py-0.5 text-xs font-semibold ${badgeTones[tone]}`}>{children}</span>
}

// ---------------------------------------------------------------- Input (labelled, with error)

export function Field({
  label,
  error,
  hint,
  ...input
}: { label: string; error?: string; hint?: string } & InputHTMLAttributes<HTMLInputElement>) {
  const id = useId()
  return (
    <div>
      <label htmlFor={input.id ?? id} className="mb-1.5 block text-sm font-medium text-ink">
        {label}
      </label>
      <input
        id={input.id ?? id}
        aria-invalid={!!error}
        aria-describedby={error ? `${id}-error` : hint ? `${id}-hint` : undefined}
        className={`input ${error ? 'border-rose-500 focus:border-rose-500 focus:ring-rose-500/15' : ''}`}
        {...input}
      />
      {hint && !error && (
        <p id={`${id}-hint`} className="mt-1 text-xs text-ink-subtle">
          {hint}
        </p>
      )}
      {error && (
        <p id={`${id}-error`} className="mt-1 text-xs font-medium text-rose-600 dark:text-rose-400">
          {error}
        </p>
      )}
    </div>
  )
}

// ---------------------------------------------------------------- Alert

export function Alert({ kind = 'error', children }: { kind?: 'error' | 'success' | 'info' | 'warning'; children: ReactNode }) {
  const styles = {
    error: 'border-rose-500/30 bg-rose-500/8 text-rose-800 dark:text-rose-200',
    success: 'border-lagoon-500/30 bg-lagoon-500/10 text-lagoon-900 dark:text-lagoon-100',
    info: 'border-sky-500/30 bg-sky-500/8 text-sky-900 dark:text-sky-100',
    warning: 'border-saffron-500/40 bg-saffron-400/12 text-saffron-900 dark:text-saffron-100',
  }[kind]
  return (
    <div role={kind === 'error' ? 'alert' : undefined} className={`rounded-xl border px-4 py-3 text-sm ${styles}`}>
      {children}
    </div>
  )
}

// ---------------------------------------------------------------- Page title

export function PageTitle({ children, subtitle, actions }: { children: ReactNode; subtitle?: ReactNode; actions?: ReactNode }) {
  return (
    <div className="mb-6 flex flex-wrap items-end justify-between gap-3">
      <div>
        <h1 className="text-3xl font-bold text-ink sm:text-4xl">{children}</h1>
        {subtitle && <p className="mt-1 text-ink-muted">{subtitle}</p>}
      </div>
      {actions}
    </div>
  )
}

// ---------------------------------------------------------------- Skeleton

/** A grey shimmering placeholder shown while data loads (feels faster than a spinner). */
export function Skeleton({ className = '' }: { className?: string }) {
  return (
    <div aria-hidden className={`relative overflow-hidden rounded-lg bg-surface-muted ${className}`}>
      <div className="absolute inset-0 -translate-x-full bg-gradient-to-r from-transparent via-white/40 to-transparent [animation:shimmer_1.4s_infinite] dark:via-white/5" />
    </div>
  )
}

export function Spinner({ label }: { label?: string }) {
  const { t } = useTranslation()
  return (
    <div role="status" className="flex items-center justify-center gap-3 py-12 text-ink-muted">
      <span aria-hidden className="h-5 w-5 animate-spin rounded-full border-2 border-brand-500 border-t-transparent" />
      {label ?? t('common.loading')}
    </div>
  )
}

// ---------------------------------------------------------------- Empty state

export function EmptyState({ icon = '🎟️', title, children, action }: { icon?: string; title: string; children?: ReactNode; action?: ReactNode }) {
  return (
    <div className="card flex flex-col items-center gap-3 px-6 py-14 text-center">
      <span aria-hidden className="text-5xl">
        {icon}
      </span>
      <h2 className="text-xl font-bold text-ink">{title}</h2>
      {children && <p className="max-w-md text-ink-muted">{children}</p>}
      {action}
    </div>
  )
}

// ---------------------------------------------------------------- Modal

/**
 * A dialog on top of the page. Uses the native <dialog> element, which gives us
 * focus trapping, Escape-to-close and a backdrop for free (good for accessibility).
 */
export function Modal({ open, onClose, title, children }: { open: boolean; onClose: () => void; title: string; children: ReactNode }) {
  const ref = useRef<HTMLDialogElement>(null)
  const titleId = useId()
  const { t } = useTranslation()

  useEffect(() => {
    const dialog = ref.current
    if (!dialog) return
    if (open && !dialog.open) dialog.showModal()
    if (!open && dialog.open) dialog.close()
  }, [open])

  return (
    <dialog
      ref={ref}
      aria-labelledby={titleId}
      onClose={onClose}
      onClick={(e) => e.target === ref.current && onClose()} // click on the backdrop closes it
      className="m-auto w-[min(92vw,28rem)] rounded-2xl border border-line bg-surface p-0 text-ink shadow-2xl backdrop:bg-black/50 backdrop:backdrop-blur-sm"
    >
      <div className="p-6">
        <div className="mb-4 flex items-start justify-between gap-4">
          <h2 id={titleId} className="text-xl font-bold">
            {title}
          </h2>
          <button type="button" onClick={onClose} className="btn-ghost -mr-2 -mt-1 px-2 py-1" aria-label={t('common.close')}>
            ✕
          </button>
        </div>
        {children}
      </div>
    </dialog>
  )
}
