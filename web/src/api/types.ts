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

export type Category = { id: number; name: string }

export type EventStatus = 'Draft' | 'Published' | 'Cancelled'

/** One page of results plus paging numbers (PagedResult<T> in C#). */
export type PagedResult<T> = {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
  hasPreviousPage: boolean
  hasNextPage: boolean
}

export type EventSummary = {
  id: string
  title: string
  city: string
  venue: string
  startsAt: string
  endsAt: string
  status: EventStatus
  categoryId: number
  categoryName: string
  imageUrl: string | null
  minPriceLkr: number | null
  seatsLeft: number
  /** Total seats across all ticket types. */
  capacity: number
}

export type TicketType = {
  id: string
  name: string
  priceLkr: number
  capacity: number
  sold: number
  held: number
  available: number
}

export type EventDetail = {
  id: string
  organizerId: string
  categoryId: number
  categoryName: string
  title: string
  description: string
  city: string
  venue: string
  startsAt: string
  endsAt: string
  imageUrl: string | null
  status: EventStatus
  createdAt: string
  updatedAt: string
  ticketTypes: TicketType[]
}

export type OrderStatus = 'Pending' | 'Paid' | 'Expired' | 'Cancelled' | 'Refunded'

export type OrderItem = {
  ticketTypeId: string
  ticketTypeName: string
  quantity: number
  unitPriceLkr: number
  lineTotalLkr: number
}

export type Order = {
  id: string
  eventId: string
  eventTitle: string
  status: OrderStatus
  /** What the buyer pays (subtotal minus promo discount). */
  totalLkr: number
  createdAt: string
  expiresAt: string
  items: OrderItem[]
  subtotalLkr: number
  discountLkr: number
  promoCode: string | null
}

/** A discount code an organizer created for one event. */
export type PromoCode = {
  id: string
  eventId: string
  code: string
  percentOff: number | null
  amountOffLkr: number | null
  maxUses: number | null
  usedCount: number
  validFrom: string | null
  validTo: string | null
  isActive: boolean
  createdAt: string
}

export type PromoCodeInput = {
  code: string
  percentOff: number | null
  amountOffLkr: number | null
  maxUses: number | null
  validFrom: string | null
  validTo: string | null
  isActive: boolean
}

export type Checkout = { checkoutUrl: string; sessionId: string; expiresAt: string }

export type TicketStatus = 'Valid' | 'Used' | 'Cancelled' | 'Transferred'

export type MyTicket = {
  id: string
  orderId: string
  eventId: string
  eventTitle: string
  startsAt: string
  endsAt: string
  venue: string
  city: string
  ticketTypeName: string
  status: TicketStatus
  issuedAt: string
  usedAt: string | null
}

export type OrganizerRequestStatus = 'Pending' | 'Approved' | 'Rejected'

export type OrganizerRequest = {
  userId: string
  email: string
  fullName: string
  orgName: string
  phone: string
  status: OrganizerRequestStatus
  createdAt: string
  reviewedAt: string | null
  rejectionReason: string | null
}

export type EventStaffResult = { eventId: string; userId: string; email: string; roleGranted: boolean; alreadyAssigned: boolean }

export type CheckInCount = { eventId: string; checkedIn: number; ticketsIssued: number }

export type TicketTypeStats = {
  id: string
  name: string
  priceLkr: number
  capacity: number
  sold: number
  held: number
  available: number
  revenueLkr: number
}

export type DailySales = { date: string; tickets: number; revenueLkr: number }

export type EventStats = {
  eventId: string
  title: string
  capacity: number
  ticketsSold: number
  ticketsHeld: number
  available: number
  revenueLkr: number
  checkedIn: number
  ticketTypes: TicketTypeStats[]
  salesPerDay: DailySales[]
}

export type Attendee = {
  ticketId: string
  holderName: string
  email: string
  ticketType: string
  orderId: string
  paidAt: string | null
  checkedInAt: string | null
}

export type CheckInResult = 'Valid' | 'AlreadyUsed' | 'Invalid' | 'WrongEvent' | 'NotAllowed'

export type CheckInResponse = {
  result: CheckInResult
  message: string
  ticketType: string | null
  holderName: string | null
  usedAt: string | null
}

export type ScannableEvent = { id: string; title: string; startsAt: string; venue: string; city: string }

/** Body for creating/updating an event (times in UTC ISO format). */
export type EventInput = {
  categoryId: number
  title: string
  description: string
  city: string
  venue: string
  startsAt: string
  endsAt: string
}

/** Who is logged in (read from the access token's claims). */
export type CurrentUser = {
  id: string
  email: string
  name: string
  roles: Role[]
}

export type WaitlistStatus = 'Waiting' | 'Offered' | 'Accepted' | 'Expired' | 'Cancelled'

/** One of my waitlist entries (position while Waiting; order + deadline while Offered). */
export type WaitlistEntry = {
  id: string
  eventId: string
  eventTitle: string
  eventStartsAt: string
  ticketTypeId: string
  ticketTypeName: string
  quantity: number
  status: WaitlistStatus
  position: number | null
  createdAt: string
  offerOrderId: string | null
  offerExpiresAt: string | null
}
