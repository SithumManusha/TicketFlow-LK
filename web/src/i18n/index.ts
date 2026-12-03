// Translations (i18n = "internationalisation": i + 18 letters + n).
//
// How it works:
//  - Every text on screen comes from a dictionary: en.ts (English, the source),
//    si.ts (Sinhala) and ta.ts (Tamil). Components call t('nav.events') and get the
//    text in the current language.
//  - The chosen language is saved in localStorage, so it survives a reload.
//  - <html lang="si"> is updated too: screen readers then use the right voice, and
//    the browser picks the right font (Noto Sans Sinhala / Tamil, see index.css).
//
// NOTE: the Sinhala and Tamil texts were drafted by machine translation and still need a
// review by a native speaker before real users see them.

import i18n from 'i18next'
import { initReactI18next } from 'react-i18next'
import { en } from './locales/en'
import { si } from './locales/si'
import { ta } from './locales/ta'

export const LANGUAGES = [
  { code: 'en', label: 'English', short: 'EN' },
  { code: 'si', label: 'සිංහල', short: 'සිං' },
  { code: 'ta', label: 'தமிழ்', short: 'த' },
] as const

export type LanguageCode = (typeof LANGUAGES)[number]['code']

export const LANGUAGE_KEY = 'ticketflow.lang'

function storedLanguage(): LanguageCode {
  try {
    const saved = localStorage.getItem(LANGUAGE_KEY)
    if (saved === 'en' || saved === 'si' || saved === 'ta') return saved
  } catch {
    // localStorage blocked (private mode in some browsers): just use English.
  }
  return 'en'
}

void i18n.use(initReactI18next).init({
  resources: { en: { translation: en }, si: { translation: si }, ta: { translation: ta } },
  lng: storedLanguage(),
  fallbackLng: 'en', // a key missing in si/ta shows the English text instead of the key name
  interpolation: { escapeValue: false }, // React already escapes text
  returnNull: false,
})

// Keep <html lang> in step with the language (also on the first load).
document.documentElement.lang = i18n.language
i18n.on('languageChanged', (lng) => {
  document.documentElement.lang = lng
  try {
    localStorage.setItem(LANGUAGE_KEY, lng)
  } catch {
    // not saved; it still works for this visit
  }
})

export default i18n
