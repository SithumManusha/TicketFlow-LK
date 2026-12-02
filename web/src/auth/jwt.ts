import type { CurrentUser, Role } from '../api/types'

// A JWT is three Base64Url parts: header.payload.signature.
// The browser can READ the payload (it's not encrypted) to know the user's name
// and roles for the UI. It can't CHANGE it: the API checks the signature, so
// hiding a menu item here is only convenience, never security.

type Claims = {
  sub: string
  email: string
  name: string
  role?: string | string[]
  exp: number
}

export function decodeUser(accessToken: string): CurrentUser | null {
  try {
    const payload = accessToken.split('.')[1]
    const base64 = payload.replace(/-/g, '+').replace(/_/g, '/')
    const json = decodeURIComponent(
      atob(base64)
        .split('')
        .map((c) => `%${c.charCodeAt(0).toString(16).padStart(2, '0')}`)
        .join(''),
    )
    const claims = JSON.parse(json) as Claims
    const roles = claims.role === undefined ? [] : Array.isArray(claims.role) ? claims.role : [claims.role]
    return { id: claims.sub, email: claims.email, name: claims.name, roles: roles as Role[] }
  } catch {
    return null
  }
}
