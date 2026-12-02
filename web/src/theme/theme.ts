import { createContext, useContext } from 'react'

/** "system" follows the phone/computer setting; the others force a theme. */
export type ThemeChoice = 'light' | 'dark' | 'system'

export type ThemeState = {
  choice: ThemeChoice
  /** What is actually shown right now. */
  resolved: 'light' | 'dark'
  setChoice: (choice: ThemeChoice) => void
}

export const ThemeContext = createContext<ThemeState | null>(null)

export const THEME_KEY = 'ticketflow.theme'

export function useTheme() {
  const context = useContext(ThemeContext)
  if (!context) throw new Error('useTheme must be used inside <ThemeProvider>')
  return context
}

/** The theme to use before React starts (avoids a white flash on dark devices). */
export function readStoredChoice(): ThemeChoice {
  const stored = localStorage.getItem(THEME_KEY)
  return stored === 'light' || stored === 'dark' ? stored : 'system'
}
