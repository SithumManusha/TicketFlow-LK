// A small typed wrapper around fetch() for talking to the TicketFlow API.
//
// What it does for every call:
//   1. Prefixes the API base URL (VITE_API_URL from .env.development).
//   2. Sends JSON and adds "Authorization: Bearer <access token>" when logged in.
//   3. If the API answers 401 (access token expired), it uses the refresh token
//      ONCE to get a new pair and repeats the request. If that fails, you're logged out.
//   4. Turns error responses (ProblemDetails JSON) into an ApiError you can show,
//      translated into the chosen language where we know the message (i18n/serverMessages.ts).

import { translateServerMessage, translateStatusTitle } from '../i18n/serverMessages'
import { tokenStore } from './tokenStore'
import type { AuthResponse, ProblemDetails } from './types'

export const API_URL = (import.meta.env.VITE_API_URL as string | undefined)?.replace(/\/$/, '') ?? 'http://localhost:5107'

/** An error answer from the API, with field errors for forms when there are any. */
export class ApiError extends Error {
  readonly status: number
  readonly title: string
  readonly fieldErrors: Record<string, string[]>

  constructor(status: number, problem: ProblemDetails | null) {
    const title = translateStatusTitle(status, problem?.title ?? 'Error')
    super(problem?.detail ? translateServerMessage(problem.detail) : title)
    this.status = status
    this.title = title
    // Field messages (from validation) are translated too, where we know them.
    this.fieldErrors = Object.fromEntries(
      Object.entries(problem?.errors ?? {}).map(([field, messages]) => [field, messages.map(translateServerMessage)]),
    )
  }

  /** First error message for a form field, matching the API's names case-insensitively ("Title" vs "title"). */
  fieldError(field: string): string | undefined {
    const key = Object.keys(this.fieldErrors).find((k) => k.toLowerCase() === field.toLowerCase())
    return key ? this.fieldErrors[key][0] : undefined
  }

  /** All messages joined, for a banner at the top of a form. */
  get allMessages(): string {
    const fields = Object.values(this.fieldErrors).flat()
    return fields.length > 0 ? fields.join(' ') : this.message
  }
}

type Options = {
  method?: 'GET' | 'POST' | 'PUT' | 'DELETE'
  body?: unknown
  /** Send the access token (default true). */
  auth?: boolean
  signal?: AbortSignal
  /** Extra request headers (e.g. If-None-Match). */
  headers?: Record<string, string>
}

/** Call the API and get JSON back (or undefined for 204 No Content). */
export async function api<T>(path: string, options: Options = {}): Promise<T> {
  const response = await send(path, options)
  if (response.status === 204) {
    return undefined as T
  }
  return (await response.json()) as T
}

/**
 * GET with an ETag: sends If-None-Match, and returns null when the server answers
 * 304 Not Modified (our saved copy is still current). Used for the offline scanner manifest.
 */
export async function apiIfChanged<T>(path: string, etag: string | null): Promise<{ data: T; etag: string | null } | null> {
  const response = await send(path, { headers: etag ? { 'If-None-Match': etag } : undefined })
  if (response.status === 304) {
    return null
  }
  return { data: (await response.json()) as T, etag: response.headers.get('ETag') }
}

/** Call the API and get a binary file back (e.g. the QR code PNG). */
export async function apiBlob(path: string, options: Options = {}): Promise<Blob> {
  const response = await send(path, options)
  return response.blob()
}

async function send(path: string, options: Options, isRetry = false): Promise<Response> {
  const { method = 'GET', body, auth = true, signal } = options
  const headers: Record<string, string> = { ...options.headers }

  // FormData (file upload) sets its own Content-Type with the multipart boundary.
  const isForm = body instanceof FormData
  if (body !== undefined && !isForm) {
    headers['Content-Type'] = 'application/json'
  }

  const token = tokenStore.getAccessToken()
  if (auth && token) {
    headers.Authorization = `Bearer ${token}`
  }

  const response = await fetch(`${API_URL}${path}`, {
    method,
    headers,
    signal,
    body: body === undefined ? undefined : isForm ? body : JSON.stringify(body),
  })

  // Access token expired? Refresh once and try again.
  if (response.status === 401 && auth && !isRetry && tokenStore.getRefreshToken()) {
    const refreshed = await refreshTokens()
    if (refreshed) {
      return send(path, options, true)
    }
  }

  // 304 isn't "ok" for fetch, but it's a normal answer to If-None-Match.
  if (!response.ok && response.status !== 304) {
    throw new ApiError(response.status, await readProblem(response))
  }

  return response
}

async function readProblem(response: Response): Promise<ProblemDetails | null> {
  try {
    return (await response.json()) as ProblemDetails
  } catch {
    return null
  }
}

// If several requests get 401 at the same time, they must share ONE refresh call:
// refresh tokens are single-use, so a second parallel refresh would look like
// token theft to the API and log the user out everywhere.
let refreshInFlight: Promise<boolean> | null = null

/** Swap the refresh token for a new token pair. Returns false (and logs out) if it failed. */
export function refreshTokens(): Promise<boolean> {
  if (refreshInFlight) {
    return refreshInFlight
  }

  const refreshToken = tokenStore.getRefreshToken()
  if (!refreshToken) {
    return Promise.resolve(false)
  }

  refreshInFlight = (async () => {
    try {
      const response = await fetch(`${API_URL}/api/auth/refresh`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ refreshToken }),
      })
      if (!response.ok) {
        tokenStore.clear()
        return false
      }
      const tokens = (await response.json()) as AuthResponse
      tokenStore.set(tokens.accessToken, tokens.refreshToken)
      return true
    } catch {
      return false // network problem: keep the refresh token, try again later
    } finally {
      refreshInFlight = null
    }
  })()

  return refreshInFlight
}
