// Where the login tokens live in the browser.
//
// - The ACCESS token (short-lived JWT, 60 min) is kept only in memory (a variable).
//   It disappears on page reload, which is fine: we get a new one from the refresh token.
// - The REFRESH token (7 days) is kept in localStorage so you stay logged in after
//   closing the tab. Trade-off: JavaScript on the page can read localStorage, so an
//   XSS bug could steal it. A stricter design puts it in an httpOnly cookie instead;
//   we keep it simple for now and rotate it on every use (the API detects reuse).

const REFRESH_KEY = 'ticketflow.refreshToken'

let accessToken: string | null = null
const listeners = new Set<() => void>()

function notify() {
  listeners.forEach((listener) => listener())
}

export const tokenStore = {
  getAccessToken: () => accessToken,

  getRefreshToken: () => localStorage.getItem(REFRESH_KEY),

  /** Save a fresh token pair (after login or refresh). */
  set(newAccessToken: string, newRefreshToken: string) {
    accessToken = newAccessToken
    localStorage.setItem(REFRESH_KEY, newRefreshToken)
    notify()
  },

  /** Forget everything (logout, or the refresh token stopped working). */
  clear() {
    accessToken = null
    localStorage.removeItem(REFRESH_KEY)
    notify()
  },

  /** Run a callback whenever the tokens change. Returns an "unsubscribe" function. */
  subscribe(listener: () => void) {
    listeners.add(listener)
    return () => {
      listeners.delete(listener)
    }
  },
}
