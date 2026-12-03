import { lazy, Suspense } from 'react'
import { Route, Routes } from 'react-router'
import { Layout } from './components/Layout'
import { RequireAuth } from './components/RequireAuth'
import { Spinner } from './components/ui'
import { BecomeOrganizerPage } from './pages/BecomeOrganizerPage'
import { CheckoutCancelPage, CheckoutSuccessPage } from './pages/CheckoutResultPages'
import { EventDetailPage } from './pages/EventDetailPage'
import { HomePage } from './pages/HomePage'
import { LoginPage } from './pages/LoginPage'
import { MyOrdersPage } from './pages/MyOrdersPage'
import { MyTicketsPage } from './pages/MyTicketsPage'
import { MyWaitlistPage } from './pages/MyWaitlistPage'
import { NotFoundPage } from './pages/NotFoundPage'
import { PayOrderPage } from './pages/PayOrderPage'
import { RegisterDonePage } from './pages/RegisterDonePage'
import { RegisterPage } from './pages/RegisterPage'

// Pages only some users need (organizers, admins, gate staff) are loaded on demand
// ("code splitting"): buyers never download the chart library or the QR camera code.
const EventEditorPage = lazy(() => import('./pages/organizer/EventEditorPage').then((m) => ({ default: m.EventEditorPage })))
const OrganizerEventsPage = lazy(() => import('./pages/organizer/OrganizerEventsPage').then((m) => ({ default: m.OrganizerEventsPage })))
const AdminPage = lazy(() => import('./pages/AdminPage').then((m) => ({ default: m.AdminPage })))
const ScanPage = lazy(() => import('./pages/ScanPage').then((m) => ({ default: m.ScanPage })))

/** All the pages of the app and their URLs. */
export default function App() {
  return (
    <Suspense fallback={<Spinner />}>
    <Routes>
      <Route element={<Layout />}>
        <Route index element={<HomePage />} />
        <Route path="events/:id" element={<EventDetailPage />} />
        <Route path="login" element={<LoginPage />} />
        <Route path="register" element={<RegisterPage />} />
        <Route path="register/done" element={<RegisterDonePage />} />

        {/* Buying and my stuff (logged in) */}
        <Route path="orders/:id/pay" element={<RequireAuth><PayOrderPage /></RequireAuth>} />
        <Route path="checkout/success" element={<RequireAuth><CheckoutSuccessPage /></RequireAuth>} />
        <Route path="checkout/cancel" element={<RequireAuth><CheckoutCancelPage /></RequireAuth>} />
        <Route path="my/tickets" element={<RequireAuth><MyTicketsPage /></RequireAuth>} />
        <Route path="my/orders" element={<RequireAuth><MyOrdersPage /></RequireAuth>} />
        <Route path="my/waitlist" element={<RequireAuth><MyWaitlistPage /></RequireAuth>} />
        <Route path="become-organizer" element={<RequireAuth><BecomeOrganizerPage /></RequireAuth>} />

        {/* Organizer area */}
        <Route path="organizer" element={<RequireAuth roles={['Organizer']}><OrganizerEventsPage /></RequireAuth>} />
        <Route path="organizer/events/new" element={<RequireAuth roles={['Organizer']}><EventEditorPage /></RequireAuth>} />
        <Route path="organizer/events/:id" element={<RequireAuth roles={['Organizer']}><EventEditorPage /></RequireAuth>} />

        {/* Gate scanner */}
        <Route path="scan" element={<RequireAuth roles={['GateStaff', 'Organizer', 'Admin']}><ScanPage /></RequireAuth>} />

        {/* Admin */}
        <Route path="admin" element={<RequireAuth roles={['Admin']}><AdminPage /></RequireAuth>} />

        <Route path="*" element={<NotFoundPage />} />
      </Route>
    </Routes>
    </Suspense>
  )
}
