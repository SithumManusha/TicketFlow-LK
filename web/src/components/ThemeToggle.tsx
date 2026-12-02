import { useTheme, type ThemeChoice } from '../theme/theme'

const NEXT: Record<ThemeChoice, ThemeChoice> = { system: 'light', light: 'dark', dark: 'system' }
const ICON: Record<ThemeChoice, string> = { system: '🖥️', light: '☀️', dark: '🌙' }
const LABEL: Record<ThemeChoice, string> = { system: 'Theme: system', light: 'Theme: light', dark: 'Theme: dark' }

/** One button that cycles system → light → dark (the choice is remembered). */
export function ThemeToggle() {
  const { choice, setChoice } = useTheme()
  return (
    <button
      type="button"
      className="btn-ghost h-10 w-10 p-0 text-lg"
      onClick={() => setChoice(NEXT[choice])}
      aria-label={`${LABEL[choice]}. Click to change.`}
      title={LABEL[choice]}
    >
      <span aria-hidden>{ICON[choice]}</span>
    </button>
  )
}
