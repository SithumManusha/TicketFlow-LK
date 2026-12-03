// The API answers in English (ProblemDetails "title" + "detail", check-in messages...).
// This file turns the messages a user can actually see into the chosen language.
//
//  - Exact sentences map to a key in the "server" section of the dictionaries.
//  - Sentences with a changing part (a number, a name, a time) use a regular
//    expression; the captured parts are passed into the translation as {{values}}.
//  - Anything we don't know is shown unchanged (English), so a new API message
//    never disappears; it just isn't translated until it's added here.

import i18n from './index'

const EXACT: Record<string, string> = {
  'Invalid email or password.': 'invalidLogin',
  'Please confirm your email first.': 'confirmEmailFirst',
  'The confirmation link is invalid or has expired.': 'confirmLinkInvalid',
  'Event not found.': 'eventNotFound',
  'Order not found.': 'orderNotFound',
  'Ticket not found.': 'ticketNotFound',
  'Ticket type not found.': 'ticketTypeNotFound',
  'User not found.': 'userNotFound',
  'Waitlist entry not found.': 'waitlistEntryNotFound',
  'This event has already started.': 'eventStarted',
  'Too many people are buying right now, please try again.': 'tooBusy',
  'You already have a pending order for this event. Pay for it or cancel it first.': 'alreadyPending',
  "This order's seat hold has expired. Please reserve again.": 'holdExpired',
  'Payments are not configured.': 'paymentsOff',
  'The payment provider is not available right now. Please try again.': 'paymentProviderDown',
  'This order can no longer be confirmed.': 'orderNoLongerConfirmable',
  'That promo code is not valid.': 'promoInvalid',
  'This promo code has been fully used.': 'promoUsedUp',
  'Seats were just offered to you. Check your waitlist.': 'seatsJustOffered',
  'No user with that email. Ask them to register first.': 'noSuchUser',
  "The event has already started; tickets can't be transferred any more.": 'transferTooLate',
  'This ticket was already transferred or used.': 'ticketAlreadyMoved',
  'You have already applied to become an organizer.': 'alreadyApplied',
  'This item was changed by someone else. Please reload and try again.': 'changedBySomeoneElse',
  'Please try again later.': 'tryLater',
  'Choose at least one ticket.': 'chooseAtLeastOne',
  // Gate check-in (online answers and the offline scanner's own messages)
  'Welcome! Ticket accepted.': 'checkinWelcome',
  'This is not a valid TicketFlow ticket.': 'checkinNotValid',
  'You are not assigned to scan tickets for this event.': 'checkinNotAssigned',
  'This ticket is for a different event.': 'checkinWrongEvent',
  'Ticket was transferred': 'checkinTransferred',
  'This ticket has been cancelled.': 'checkinCancelled',
  'This ticket was already used.': 'checkinAlreadyUsed',
  'No offline ticket list for this event. Connect once to download it.': 'offlineNoList',
  'Not on this event’s ticket list (offline check).': 'offlineNotOnList',
  'This ticket was already used (offline check).': 'offlineAlreadyUsed',
  'Already let in at this gate.': 'offlineLetInHere',
  'Welcome! (offline: will sync later)': 'offlineWelcome',
  'Checked in.': 'syncCheckedIn',
  'Already uploaded.': 'syncAlreadyUploaded',
  'Too many scanners at once, please sync again.': 'syncTooBusy',
}

const PATTERNS: Array<[RegExp, string, string[]]> = [
  [/^Only (\d+) tickets left for (.+)\.$/, 'soldOut', ['count', 'name']],
  [/^Only pending orders can be (cancelled|paid) \(this one is (\w+)\)\.$/, 'onlyPending', ['action', 'status']],
  [/^This ticket was already used at (\d\d:\d\d) UTC\.$/, 'checkinAlreadyUsedAt', ['time']],
  [/^Already scanned at ([\d:]+) UTC by another gate\.$/, 'syncScannedElsewhere', ['time']],
  [/^Also scanned later at ([\d:]+) UTC by another gate\. This earlier scan counts\.$/, 'syncEarlierWins', ['time']],
  [/^This event already has the code (.+)\.$/, 'promoExists', ['code']],
  [/^You can wait for 1 to (\d+) tickets\.$/, 'waitlistQuantity', ['max']],
]

/** The message in the current language (or unchanged if we don't know it). */
export function translateServerMessage(message: string): string {
  if (i18n.language === 'en' || !message) return message
  const trimmed = message.trim()

  const key = EXACT[trimmed]
  if (key) return i18n.t(`server.${key}`)

  for (const [pattern, patternKey, names] of PATTERNS) {
    const match = pattern.exec(trimmed)
    if (match) {
      const values: Record<string, string | number> = {}
      names.forEach((name, i) => (values[name] = name === 'status' ? i18n.t(`status.${match[i + 1]}`) : match[i + 1]))
      if (patternKey === 'onlyPending') values.action = i18n.t(`server.action_${match[1]}`)
      return i18n.t(`server.${patternKey}`, values)
    }
  }

  // "Rejected by server: <message>" from the offline sync queue
  if (trimmed.startsWith('Rejected by server: ')) {
    return i18n.t('server.rejectedByServer', { reason: translateServerMessage(trimmed.slice('Rejected by server: '.length)) })
  }

  return message
}

/** A translated title for an HTTP error status (ProblemDetails "title"). */
export function translateStatusTitle(status: number, fallback: string): string {
  const key = `httpStatus.${status}`
  return i18n.exists(key) ? i18n.t(key) : fallback
}
