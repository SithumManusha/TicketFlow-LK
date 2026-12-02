import { useContext } from 'react'
import { AuthContext } from './authContext'

/** Who is logged in, plus login/logout functions. Must be used inside <AuthProvider>. */
export function useAuth() {
  const context = useContext(AuthContext)
  if (!context) {
    throw new Error('useAuth must be used inside <AuthProvider>')
  }
  return context
}
