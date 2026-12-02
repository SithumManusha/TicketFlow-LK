import { createContext } from 'react'
import type { CurrentUser, Role } from '../api/types'

export type AuthState = {
  /** null = not logged in. */
  user: CurrentUser | null
  /** True while we try to restore the session on page load. */
  loading: boolean
  login: (email: string, password: string) => Promise<void>
  register: (email: string, password: string, fullName: string) => Promise<void>
  logout: () => Promise<void>
  hasRole: (...roles: Role[]) => boolean
}

// The value is provided by <AuthProvider>; useAuth() reads it.
export const AuthContext = createContext<AuthState | null>(null)
