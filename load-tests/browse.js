// BROWSE TEST: 200 people keep loading the event list (GET /api/events) for 60 seconds.
//
// run.ps1 runs it twice: once with the Redis catalogue cache ON and once with it OFF
// (Caching__Enabled=false), so docs/load-test.md can compare the two.
//
//   k6 run -e BASE_URL=http://localhost:8082 -e LABEL=redis-on load-tests/browse.js
//
// Each VU loads the first page, sometimes a filtered page (like a real visitor using the
// category chips or the search box), then "reads" for 0.5-1.5 s before the next click.
// -e THINK=0 removes that pause: every VU fires requests back to back, which measures
// the most the API can serve (throughput) instead of a realistic crowd.

import http from 'k6/http'
import { check, sleep } from 'k6'

const BASE = __ENV.BASE_URL || 'http://localhost:8082'
const THINK = __ENV.THINK !== '0'

export const options = {
  scenarios: {
    browse: { executor: 'constant-vus', vus: Number(__ENV.VUS || 200), duration: __ENV.DURATION || '60s' },
  },
  thresholds: {
    http_req_failed: ['rate<0.01'], // under 1% errors
    'http_req_duration{name:GET /api/events}': ['p(95)<1000'], // a loose sanity bound for a laptop
  },
  summaryTrendStats: ['min', 'med', 'avg', 'p(90)', 'p(95)', 'p(99)', 'max'],
  tags: { cache: __ENV.LABEL || 'unknown' },
}

// A few different list URLs, so the cache holds more than one key.
const QUERIES = ['', '?page=1', '?categoryId=1', '?city=Colombo', '?search=festival', '?categoryId=3']

export default function () {
  const query = Math.random() < 0.6 ? '' : QUERIES[Math.floor(Math.random() * QUERIES.length)]
  const res = http.get(`${BASE}/api/events${query}`, { tags: { name: 'GET /api/events' } })
  check(res, { 'status 200': (r) => r.status === 200 })
  if (THINK) sleep(0.5 + Math.random())
}
