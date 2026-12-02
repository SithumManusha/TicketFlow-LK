import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react'
import { api, refreshTokens } from '../api/client'
import { tokenStore } from '../api/tokenStore'
import type { AuthResponse, CurrentUser, Role } from '../api/types'
import { AuthContext, type AuthState } from './authContext'
import { decodeUser } from './jwt'

/** Wrap the app in this so every page can ask "who is logged in?" via useAuth(). */
export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<CurrentUser | null>(null)
  // "Loading" only if there is a saved session to restore.
  const [loading, setLoading] = useState(() => tokenStore.getRefreshToken() !== null)

  // Keep `user` in sync with the token store (login, refresh, logout, failed refresh).
  useEffect(() => {
    const unsubscribe = tokenStore.subscribe(() => {
      const token = tokenStore.getAccessToken()
      setUser(token ? decodeUser(token) : null)
    })

    // On page load the access token is gone (memory only). If we still have a
    // refresh token in localStorage, quietly swap it for a new pair.
    if (tokenStore.getRefreshToken()) {
      refreshTokens().finally(() => setLoading(false))
    }

    return unsubscribe
  }, [])

  const login = useCallback(async (email: string, password: string) => {
    const tokens = await api<AuthResponse>('/api/auth/login', {
      method: 'POST',
      body: { email, password },
      auth: false,
    })
    tokenStore.set(tokens.accessToken, tokens.refreshToken)
  }, [])

  const register = useCallback(async (email: string, password: string, fullName: string) => {
    await api('/api/auth/register', { method: 'POST', body: { email, password, fullName }, auth: false })
  }, [])

  const logout = useCallback(async () => {
    const refreshToken = tokenStore.getRefreshToken()
    try {
      if (refreshToken) {
        // Revoke the refresh token on the server too, not just forget it here.
        await api('/api/auth/logout', { method: 'POST', body: { refreshToken } })
      }
    } catch {
      // Logging out locally must work even if the API is unreachable.
    } finally {
      tokenStore.clear()
    }
  }, [])

  const hasRole = useCallback((...roles: Role[]) => !!user && roles.some((r) => user.roles.includes(r)), [user])

  const value = useMemo<AuthState>(
    () => ({ user, loading, login, register, logout, hasRole }),
    [user, loading, login, register, logout, hasRole],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
