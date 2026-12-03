import { NavLink, Outlet, useNavigate } from 'react-router'
import { useAuth } from '../auth/useAuth'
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

  const handleLogout = async () => {
    await logout()
    toast.show('You are logged out.')
    navigate('/')
  }

  return (
    <div className="flex min-h-screen flex-col">
      <a href="#main" className="sr-only focus:not-sr-only focus:fixed focus:left-4 focus:top-4 focus:z-[70] focus:rounded-lg focus:bg-surface focus:px-4 focus:py-2">
        Skip to content
      </a>

      <header className="sticky top-0 z-40 border-b border-line bg-canvas/85 backdrop-blur-lg">
        <nav aria-label="Main" className="mx-auto flex max-w-6xl items-center gap-1 px-4 py-2.5">
          <NavLink to="/" className="mr-4 rounded-lg" aria-label="TicketFlow LK home">
            <Logo />
          </NavLink>

          {/* Desktop links (phones use the bottom tabs) */}
          <div className="hidden items-center gap-1 md:flex">
            <NavLink to="/" end className={linkClass}>
              Events
            </NavLink>
            {user && (
              <>
                <NavLink to="/my/tickets" className={linkClass}>
                  My tickets
                </NavLink>
                <NavLink to="/my/orders" className={linkClass}>
                  Orders
                </NavLink>
                <NavLink to="/my/waitlist" className={linkClass}>
                  Waitlist
                </NavLink>
              </>
            )}
            {hasRole('Organizer') ? (
              <NavLink to="/organizer" className={linkClass}>
                Organizer
              </NavLink>
            ) : (
              user && (
                <NavLink to="/become-organizer" className={linkClass}>
                  Sell tickets
                </NavLink>
              )
            )}
            {hasRole('GateStaff', 'Organizer', 'Admin') && (
              <NavLink to="/scan" className={linkClass}>
                Scan
              </NavLink>
            )}
            {hasRole('Admin') && (
              <NavLink to="/admin" className={linkClass}>
                Admin
              </NavLink>
            )}
          </div>

          <div className="ml-auto flex items-center gap-1.5">
            <ThemeToggle />
            {user ? (
              <>
                <span className="hidden text-sm text-ink-muted lg:inline">Hi, {user.name}</span>
                <button type="button" className="btn-secondary whitespace-nowrap px-3 py-2" onClick={handleLogout}>
                  Log out
                </button>
              </>
            ) : (
              <>
                <NavLink to="/login" className="btn-ghost hidden whitespace-nowrap px-3 py-2 sm:inline-flex">
                  Log in
                </NavLink>
                <NavLink to="/register" className="btn-primary whitespace-nowrap px-3 py-2">
                  Sign up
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
        <Logo withText={false} /> <span className="ml-2 align-middle">TicketFlow LK · learning project · payments run in Stripe test mode</span>
      </footer>

      <BottomTabs />
    </div>
  )
}

/** Phone-only tab bar fixed at the bottom of the screen. */
function BottomTabs() {
  const { user, hasRole } = useAuth()
  const tabs = [
    { to: '/', label: 'Events', icon: '🎪', end: true, show: true },
    { to: '/my/tickets', label: 'Tickets', icon: '🎟️', show: !!user },
    { to: '/my/orders', label: 'Orders', icon: '🧾', show: !!user },
    { to: '/organizer', label: 'Organize', icon: '📊', show: hasRole('Organizer') },
    { to: '/scan', label: 'Scan', icon: '📷', show: hasRole('GateStaff', 'Organizer', 'Admin') },
    { to: '/login', label: 'Log in', icon: '👤', show: !user },
  ].filter((t) => t.show)

  return (
    <nav
      aria-label="Tabs"
      className="fixed inset-x-0 bottom-0 z-40 border-t border-line bg-surface/95 pb-[env(safe-area-inset-bottom)] backdrop-blur-lg md:hidden"
    >
      <ul className="mx-auto flex max-w-md justify-around">
        {tabs.map((t) => (
          <li key={t.to} className="flex-1">
            <NavLink
              to={t.to}
              end={t.end}
              className={({ isActive }) =>
                `flex flex-col items-center gap-0.5 py-2 text-[11px] font-semibold ${isActive ? 'text-brand-600 dark:text-brand-300' : 'text-ink-subtle'}`
              }
            >
              <span aria-hidden className="text-xl leading-none">
                {t.icon}
              </span>
              {t.label}
            </NavLink>
          </li>
        ))}
      </ul>
    </nav>
  )
}
