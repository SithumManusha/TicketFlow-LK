import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react'
import { readStoredChoice, THEME_KEY, ThemeContext, type ThemeChoice } from './theme'

const darkQuery = () => window.matchMedia('(prefers-color-scheme: dark)')

/**
 * Light / dark mode. The choice ("light", "dark" or "system") is saved in
 * localStorage; "system" follows the device setting and updates live when it
 * changes (e.g. a phone switching to dark mode at night).
 * It works by adding/removing the "dark" class on <html> (see index.css).
 */
export function ThemeProvider({ children }: { children: ReactNode }) {
  const [choice, setChoiceState] = useState<ThemeChoice>(readStoredChoice)
  const [systemDark, setSystemDark] = useState(() => darkQuery().matches)

  // Follow OS changes.
  useEffect(() => {
    const query = darkQuery()
    const onChange = (e: MediaQueryListEvent) => setSystemDark(e.matches)
    query.addEventListener('change', onChange)
    return () => query.removeEventListener('change', onChange)
  }, [])

  const resolved = choice === 'system' ? (systemDark ? 'dark' : 'light') : choice

  // Apply to the page.
  useEffect(() => {
    document.documentElement.classList.toggle('dark', resolved === 'dark')
    document.querySelector('meta[name="theme-color"]')?.setAttribute('content', resolved === 'dark' ? '#120c10' : '#a31a43')
  }, [resolved])

  const setChoice = useCallback((next: ThemeChoice) => {
    setChoiceState(next)
    if (next === 'system') localStorage.removeItem(THEME_KEY)
    else localStorage.setItem(THEME_KEY, next)
  }, [])

  const value = useMemo(() => ({ choice, resolved, setChoice }), [choice, resolved, setChoice])
  return <ThemeContext.Provider value={value}>{children}</ThemeContext.Provider>
}
