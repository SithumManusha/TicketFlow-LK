// TypeScript shapes of the JSON the API sends and receives.
// They mirror the C# DTOs (records) in TicketFlow.Application. Enums arrive as text.

/** RFC 7807 error body returned by the API for 4xx/5xx. */
export type ProblemDetails = {
  type?: string
  title?: string
  status?: number
  detail?: string
  errors?: Record<string, string[]>
}

export type AuthResponse = {
  accessToken: string
  expiresAtUtc: string
  refreshToken: string
  refreshTokenExpiresAtUtc: string
  email: string
  fullName: string
  roles: string[]
}

export type Role = 'Admin' | 'Organizer' | 'Attendee' | 'GateStaff'

/** Who is logged in (read from the access token's claims). */
export type CurrentUser = {
  id: string
  email: string
  name: string
  roles: Role[]
}
