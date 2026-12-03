import { useTranslation } from 'react-i18next'
import { useTheme, type ThemeChoice } from '../theme/theme'

const NEXT: Record<ThemeChoice, ThemeChoice> = { system: 'light', light: 'dark', dark: 'system' }
const ICON: Record<ThemeChoice, string> = { system: '🖥️', light: '☀️', dark: '🌙' }

/** One button that cycles system → light → dark (the choice is remembered). */
export function ThemeToggle() {
  const { choice, setChoice } = useTheme()
  const { t } = useTranslation()
  const label = t(`theme.${choice}`)
  return (
    <button
      type="button"
      className="btn-ghost h-10 w-10 p-0 text-lg"
      onClick={() => setChoice(NEXT[choice])}
      aria-label={t('theme.change', { current: label })}
      title={label}
    >
      <span aria-hidden>{ICON[choice]}</span>
    </button>
  )
}
