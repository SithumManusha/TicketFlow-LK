// SPIKE TEST: 500 people press "Reserve" for a 100-seat event at the same moment.
//
// What must happen (the whole point of the optimistic-concurrency booking code):
//   exactly 100 reservations succeed (201) and the other 400 are told "sold out" (409),
//   and the database ends with Sold + Held == 100 for that ticket type. Never 101.
//
// Run it with load-tests/run.ps1 (it starts the stack in the LoadTest environment and
// passes the variables below). By hand:
//   k6 run -e BASE_URL=http://localhost:8082 -e LOADTEST_PASSWORD=... load-tests/spike.js
//
// Steps:
//   setup()    makes a fresh 100-seat event and logs in all 500 test users (not timed).
//   default()  each of the 500 virtual users (VUs) waits for the same start instant,
//              then reserves 1 seat. "Too busy, try again" answers are retried, like the
//              web app would; "sold out" is final.
//   teardown() asks the API for the seat counts straight from the database.

import http from 'k6/http'
import { check, sleep } from 'k6'
import { Counter, Trend } from 'k6/metrics'
import exec from 'k6/execution'

const BASE = __ENV.BASE_URL || 'http://localhost:8082'
const PASSWORD = __ENV.LOADTEST_PASSWORD
const USERS = Number(__ENV.USERS || 500)
const SEATS = Number(__ENV.SEATS || 100)
const MAX_ATTEMPTS = 10 // the API allows a burst of 10 order calls per user (rate limit)

const created = new Counter('reserve_created') // 201: got a seat
const soldOut = new Counter('reserve_sold_out') // 409 "sold out": final
const retries = new Counter('reserve_retries') // 409 "too busy": tried again
const unexpected = new Counter('reserve_unexpected') // anything else (500, 429, gave up...)
const dbMismatch = new Counter('db_seats_mismatch') // 1 if Sold + Held != SEATS afterwards
const timeToAnswer = new Trend('reserve_time_to_final_answer', true) // incl. retries

export const options = {
  setupTimeout: '10m',
  scenarios: {
    spike: { executor: 'per-vu-iterations', vus: USERS, iterations: 1, maxDuration: '5m' },
  },
  // The test FAILS (exit code 99) unless the numbers are exactly right.
  thresholds: {
    reserve_created: [`count==${SEATS}`],
    reserve_sold_out: [`count==${USERS - SEATS}`],
    reserve_unexpected: ['count==0'],
    db_seats_mismatch: ['count==0'],
    // Listed only so the summary shows the reserve calls on their own (a very loose bound).
    'http_req_duration{name:POST /api/orders}': ['p(99)<30000'],
    'http_req_failed{name:POST /api/orders}': ['rate<=1'],
  },
  summaryTrendStats: ['min', 'med', 'avg', 'p(90)', 'p(95)', 'p(99)', 'max'],
}

const adminHeaders = { 'X-LoadTest-Key': PASSWORD }
const json = { 'Content-Type': 'application/json' }

export function setup() {
  if (!PASSWORD) throw new Error('Set LOADTEST_PASSWORD (run.ps1 does it for you).')

  const spike = http.post(`${BASE}/api/loadtest/spike-event?capacity=${SEATS}`, null, { headers: adminHeaders })
  if (spike.status !== 200) throw new Error(`spike-event: HTTP ${spike.status} ${spike.body}`)
  const { ticketTypeId } = spike.json()

  // Log everybody in, 50 at a time (password hashing is slow on purpose).
  const tokens = []
  for (let start = 1; start <= USERS; start += 50) {
    const batch = []
    for (let i = start; i < start + 50 && i <= USERS; i++) {
      const email = `loadtest-${String(i).padStart(3, '0')}@loadtest.local`
      batch.push(['POST', `${BASE}/api/auth/login`, JSON.stringify({ email, password: PASSWORD }), { headers: json, tags: { name: 'setup-login' } }])
    }
    for (const res of http.batch(batch)) {
      if (res.status !== 200) throw new Error(`login failed: HTTP ${res.status} ${res.body}`)
      tokens.push(res.json('accessToken'))
    }
  }

  // Everyone starts at the same instant, 15 s from now (500 VUs need time to start and warm up).
  return { ticketTypeId, tokens, startAt: Date.now() + 15000 }
}

export default function (data) {
  const token = data.tokens[exec.vu.idInTest - 1]

  // Open this VU's keep-alive connection BEFORE the rush (like a buyer who already has the
  // event page open). Without this, 500 brand-new TCP connections hit the laptop's Docker
  // port forwarder in the same millisecond and some are refused before they ever reach the
  // API ("connection refused"): a laptop networking limit, not what we want to measure.
  http.get(`${BASE}/health/live`, { tags: { name: 'warm-up' } })

  const wait = data.startAt - Date.now()
  if (wait > 0) sleep(wait / 1000)

  const params = { headers: { ...json, Authorization: `Bearer ${token}` }, tags: { name: 'POST /api/orders' } }
  const body = JSON.stringify({ items: [{ ticketTypeId: data.ticketTypeId, quantity: 1 }] })
  const began = Date.now()

  for (let attempt = 1; attempt <= MAX_ATTEMPTS; attempt++) {
    const res = http.post(`${BASE}/api/orders`, body, params)

    if (res.status === 201) {
      created.add(1)
      timeToAnswer.add(Date.now() - began)
      return
    }

    const detail = res.status === 409 ? String(res.json('detail') || '') : ''
    if (res.status === 409 && /try again/i.test(detail)) {
      // Lost an optimistic-concurrency race several times in a row: back off and retry.
      retries.add(1)
      sleep((Math.random() * 80 + 20) * attempt / 1000)
      continue
    }

    if (res.status === 409) {
      soldOut.add(1)
    } else {
      unexpected.add(1)
      console.error(`VU ${exec.vu.idInTest}: HTTP ${res.status} ${res.body}`)
    }
    timeToAnswer.add(Date.now() - began)
    return
  }

  unexpected.add(1) // still "too busy" after MAX_ATTEMPTS
  console.error(`VU ${exec.vu.idInTest}: gave up after ${MAX_ATTEMPTS} attempts`)
}

export function teardown(data) {
  const res = http.get(`${BASE}/api/loadtest/ticket-types/${data.ticketTypeId}`, { headers: adminHeaders })
  const counts = res.json()
  console.log(`DB after the spike: capacity=${counts.capacity} sold=${counts.sold} held=${counts.held} sold+held=${counts.soldPlusHeld}`)
  const ok = check(counts, { [`DB Sold + Held == ${SEATS}`]: (c) => c.soldPlusHeld === SEATS })
  if (!ok) dbMismatch.add(1)
}
