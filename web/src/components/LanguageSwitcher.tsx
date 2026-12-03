import { useTranslation } from 'react-i18next'
import { LANGUAGES } from '../i18n'

/**
 * Language picker in the top bar: English / සිංහල / தமிழ்.
 * A native <select> is used on purpose: it is keyboard- and screen-reader-friendly
 * and shows the phone's own picker on mobile. The choice is saved (see i18n/index.ts).
 */
export function LanguageSwitcher() {
  const { t, i18n } = useTranslation()

  return (
    <label className="relative inline-flex items-center">
      <span className="sr-only">{t('nav.language')}</span>
      <span aria-hidden className="pointer-events-none absolute left-2.5 text-sm">
        🌐
      </span>
      <select
        value={i18n.language}
        onChange={(e) => void i18n.changeLanguage(e.target.value)}
        className="h-10 cursor-pointer appearance-none rounded-xl border border-line bg-surface py-0 pl-8 pr-2 text-sm font-semibold text-ink hover:bg-surface-muted"
        data-testid="language-switcher"
      >
        {LANGUAGES.map((l) => (
          <option key={l.code} value={l.code} lang={l.code}>
            {l.label}
          </option>
        ))}
      </select>
    </label>
  )
}
