import { useTranslation } from 'react-i18next'
import { NavLink, Outlet, useNavigate } from 'react-router'
import { useAuth } from '../auth/useAuth'
import { LanguageSwitcher } from './LanguageSwitcher'
import { Logo } from './Logo'
import { ThemeToggle } from './ThemeToggle'
import { useToast } from './ui/toast'
import { WaitlistOfferBanner } from './Waitlist'

const linkClass = ({ isActive }: { isActive: boolean }) =>
  `rounded-lg px-3 py-2 text-sm font-semibold transition ${
    isActive ? 'bg-brand-600/10 text-brand-700 dark:text-brand-300' : 'text-ink-muted hover:bg-surface-muted hover:text-ink'
  }`

/**
 * The frame around every page.
 * - Desktop/tablet: a sticky top bar with all links.
 * - Phones: a slim top bar + a bottom tab bar (easy to reach with a thumb).
 */
export function Layout() {
  const { user, hasRole, logout } = useAuth()
  const navigate = useNavigate()
  const toast = useToast()
  const { t } = useTranslation()

  const handleLogout = async () => {
    await logout()
    toast.show(t('nav.loggedOut'))
    navigate('/')
  }

  return (
    <div className="flex min-h-screen flex-col">
      <a href="#main" className="sr-only focus:not-sr-only focus:fixed focus:left-4 focus:top-4 focus:z-[70] focus:rounded-lg focus:bg-surface focus:px-4 focus:py-2">
        {t('nav.skipToContent')}
      </a>

      <header className="sticky top-0 z-40 border-b border-line bg-canvas/85 backdrop-blur-lg">
        <nav aria-label={t('nav.mainLabel')} className="mx-auto flex max-w-6xl items-center gap-1 px-4 py-2.5">
          <NavLink to="/" className="mr-4 rounded-lg" aria-label={t('nav.homeLabel')}>
            <Logo />
          </NavLink>

          {/* Desktop links (phones use the bottom tabs) */}
          <div className="hidden items-center gap-1 md:flex">
            <NavLink to="/" end className={linkClass}>
              {t('nav.events')}
            </NavLink>
            {user && (
              <>
                <NavLink to="/my/tickets" className={linkClass}>
                  {t('nav.myTickets')}
                </NavLink>
                <NavLink to="/my/orders" className={linkClass}>
                  {t('nav.orders')}
                </NavLink>
                <NavLink to="/my/waitlist" className={linkClass}>
                  {t('nav.waitlist')}
                </NavLink>
              </>
            )}
            {hasRole('Organizer') ? (
              <NavLink to="/organizer" className={linkClass}>
                {t('nav.organizer')}
              </NavLink>
            ) : (
              user && (
                <NavLink to="/become-organizer" className={linkClass}>
                  {t('nav.sellTickets')}
                </NavLink>
              )
            )}
            {hasRole('GateStaff', 'Organizer', 'Admin') && (
              <NavLink to="/scan" className={linkClass}>
                {t('nav.scan')}
              </NavLink>
            )}
            {hasRole('Admin') && (
              <NavLink to="/admin" className={linkClass}>
                {t('nav.admin')}
              </NavLink>
            )}
          </div>

          <div className="ml-auto flex items-center gap-1.5">
            <LanguageSwitcher />
            <ThemeToggle />
            {user ? (
              <>
                <span className="hidden text-sm text-ink-muted lg:inline">{t('nav.hi', { name: user.name })}</span>
                <button type="button" className="btn-secondary whitespace-nowrap px-3 py-2" onClick={handleLogout}>
                  {t('nav.logOut')}
                </button>
              </>
            ) : (
              <>
                <NavLink to="/login" className="btn-ghost hidden whitespace-nowrap px-3 py-2 sm:inline-flex">
                  {t('nav.logIn')}
                </NavLink>
                <NavLink to="/register" className="btn-primary whitespace-nowrap px-3 py-2">
                  {t('nav.signUp')}
                </NavLink>
              </>
            )}
          </div>
        </nav>
      </header>

      <main id="main" className="mx-auto w-full max-w-6xl flex-1 px-4 pb-28 pt-6 md:pb-12 md:pt-8">
        {user && <WaitlistOfferBanner />}
        <Outlet />
      </main>

      <footer className="hidden border-t border-line py-8 text-center text-xs text-ink-subtle md:block">
        <Logo withText={false} /> <span className="ml-2 align-middle">{t('nav.footer')}</span>
      </footer>

      <BottomTabs />
    </div>
  )
}

/** Phone-only tab bar fixed at the bottom of the screen. */
function BottomTabs() {
  const { user, hasRole } = useAuth()
  const { t } = useTranslation()
  const tabs = [
    { to: '/', label: t('nav.events'), icon: '🎪', end: true, show: true },
    { to: '/my/tickets', label: t('nav.tabTickets'), icon: '🎟️', show: !!user },
    { to: '/my/orders', label: t('nav.orders'), icon: '🧾', show: !!user },
    { to: '/organizer', label: t('nav.tabOrganize'), icon: '📊', show: hasRole('Organizer') },
    { to: '/scan', label: t('nav.scan'), icon: '📷', show: hasRole('GateStaff', 'Organizer', 'Admin') },
    { to: '/login', label: t('nav.logIn'), icon: '👤', show: !user },
  ].filter((tab) => tab.show)

  return (
    <nav
      aria-label={t('nav.tabsLabel')}
      className="fixed inset-x-0 bottom-0 z-40 border-t border-line bg-surface/95 pb-[env(safe-area-inset-bottom)] backdrop-blur-lg md:hidden"
    >
      <ul className="mx-auto flex max-w-md justify-around">
        {tabs.map((tab) => (
          <li key={tab.to} className="flex-1">
            <NavLink
              to={tab.to}
              end={tab.end}
              className={({ isActive }) =>
                `flex flex-col items-center gap-0.5 py-2 text-[11px] font-semibold ${isActive ? 'text-brand-600 dark:text-brand-300' : 'text-ink-subtle'}`
              }
            >
              <span aria-hidden className="text-xl leading-none">
                {tab.icon}
              </span>
              {tab.label}
            </NavLink>
          </li>
        ))}
      </ul>
    </nav>
  )
}
