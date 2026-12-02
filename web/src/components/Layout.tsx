import { NavLink, Outlet, useNavigate } from 'react-router'
import { useAuth } from '../auth/useAuth'

const linkClass = ({ isActive }: { isActive: boolean }) =>
  `rounded-md px-3 py-2 text-sm font-medium ${isActive ? 'bg-indigo-50 text-indigo-700' : 'text-slate-600 hover:text-slate-900'}`

/** The frame around every page: top navigation + the current page (<Outlet/>). */
export function Layout() {
  const { user, hasRole, logout } = useAuth()
  const navigate = useNavigate()

  const handleLogout = async () => {
    await logout()
    navigate('/')
  }

  return (
    <div className="min-h-screen">
      <header className="border-b border-slate-200 bg-white">
        <nav className="mx-auto flex max-w-6xl flex-wrap items-center gap-1 px-4 py-3">
          <NavLink to="/" className="mr-4 text-lg font-extrabold tracking-tight text-indigo-700">
            TicketFlow<span className="text-amber-500">LK</span>
          </NavLink>
          <NavLink to="/" end className={linkClass}>
            Events
          </NavLink>
          {user && (
            <>
              <NavLink to="/my/tickets" className={linkClass}>
                My tickets
              </NavLink>
              <NavLink to="/my/orders" className={linkClass}>
                My orders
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

          <div className="ml-auto flex items-center gap-2">
            {user ? (
              <>
                <span className="hidden text-sm text-slate-600 sm:inline">Hi, {user.name}</span>
                <button type="button" className="btn-secondary" onClick={handleLogout}>
                  Log out
                </button>
              </>
            ) : (
              <>
                <NavLink to="/login" className="btn-secondary">
                  Log in
                </NavLink>
                <NavLink to="/register" className="btn-primary">
                  Sign up
                </NavLink>
              </>
            )}
          </div>
        </nav>
      </header>

      <main className="mx-auto max-w-6xl px-4 py-8">
        <Outlet />
      </main>

      <footer className="border-t border-slate-200 py-6 text-center text-xs text-slate-500">
        TicketFlow LK · learning project · payments run in Stripe test mode
      </footer>
    </div>
  )
}
