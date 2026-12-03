import { useTranslation } from 'react-i18next'

/** A small "● Live" marker shown while a SignalR connection is up. */
export function LiveDot({ live }: { live: boolean }) {
  const { t } = useTranslation()
  if (!live) return null
  return (
    <span className="inline-flex items-center gap-1 text-xs font-semibold text-lagoon-700" title={t('live.tooltip')}>
      <span className="relative flex h-2 w-2">
        <span className="absolute inline-flex h-full w-full animate-ping rounded-full bg-lagoon-400 opacity-75" />
        <span className="relative inline-flex h-2 w-2 rounded-full bg-lagoon-500" />
      </span>
      {t('live.label')}
    </span>
  )
}
