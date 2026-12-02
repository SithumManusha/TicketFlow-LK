import { Route, Routes } from 'react-router'
import { Layout } from './components/Layout'
import { RequireAuth } from './components/RequireAuth'
import { CheckoutCancelPage, CheckoutSuccessPage } from './pages/CheckoutResultPages'
import { EventDetailPage } from './pages/EventDetailPage'
import { HomePage } from './pages/HomePage'
import { LoginPage } from './pages/LoginPage'
import { NotFoundPage } from './pages/NotFoundPage'
import { PayOrderPage } from './pages/PayOrderPage'
import { RegisterDonePage } from './pages/RegisterDonePage'
import { RegisterPage } from './pages/RegisterPage'

/** All the pages of the app and their URLs. */
export default function App() {
  return (
    <Routes>
      <Route element={<Layout />}>
        <Route index element={<HomePage />} />
        <Route path="events/:id" element={<EventDetailPage />} />
        <Route path="login" element={<LoginPage />} />
        <Route path="register" element={<RegisterPage />} />
        <Route path="register/done" element={<RegisterDonePage />} />

        {/* Buying (logged in) */}
        <Route path="orders/:id/pay" element={<RequireAuth><PayOrderPage /></RequireAuth>} />
        <Route path="checkout/success" element={<RequireAuth><CheckoutSuccessPage /></RequireAuth>} />
        <Route path="checkout/cancel" element={<RequireAuth><CheckoutCancelPage /></RequireAuth>} />

        <Route path="*" element={<NotFoundPage />} />
      </Route>
    </Routes>
  )
}
