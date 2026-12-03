# Load testing with k6

Two questions, answered with [k6](https://k6.io) against the **production-like Docker stack**
(`docker-compose.prod.yml`: Release build, PostgreSQL 16, Redis, Hangfire, OpenTelemetry on):

1. **Spike:** 500 people press "Reserve" for a 100-seat event at the same moment. Do exactly
   100 get a seat, and does the database agree?
2. **Browse:** 200 people keep loading the event list. What does the Redis catalogue cache buy us?

> ⚠️ **These are laptop numbers.** k6, Docker Desktop (WSL 2), the API, PostgreSQL and Redis all
> share one laptop, and all traffic goes through Docker Desktop's port forwarding. Read them as
> "the design holds up and here is the relative effect of a change", not as a capacity promise
> for a real server.

## Test machine

| | |
|---|---|
| CPU | AMD Ryzen 5 7535HS (6 cores / 12 threads) |
| RAM | 15.2 GB (Docker Desktop VM: 7.4 GB) |
| Disk | KIOXIA NVMe SSD 512 GB |
| OS | Windows 11 Home, Docker Desktop 29.10.1 (WSL 2) |
| k6 | v2.4.0 (installed with `winget install GrafanaLabs.k6`) |
| Date | 2026-12-03 |

## How to run it

```powershell
powershell -ExecutionPolicy Bypass -File load-tests\run.ps1              # spike + browse
powershell -ExecutionPolicy Bypass -File load-tests\run.ps1 -Scenario spike
```

`run.ps1` makes a random password for the test users, starts the prod stack with the
`docker-compose.loadtest.yml` overlay, runs k6, writes the results to `load-tests/results/`
(git-ignored) and puts the API back into normal Production mode at the end.

### The LoadTest environment

The overlay sets `ASPNETCORE_ENVIRONMENT=LoadTest`. **Only** in that environment:

- `LoadTestSeeder` creates 500 confirmed users (`loadtest-001@loadtest.local` …) and one
  approved organizer, all with the password of the current run (`LoadTest:UserPassword`).
- `/api/loadtest/spike-event` (a fresh 100-seat event per run) and
  `/api/loadtest/ticket-types/{id}` (Sold/Held straight from the database) exist. They also
  need the header `X-LoadTest-Key`. In every other environment they are 404.
- `appsettings.LoadTest.json` relaxes the **login** rate limit (500 logins from one IP). The
  per-user order limit (burst of 10) stays on.

Integration tests (`tests/.../LoadTest/LoadTestSetupTests.cs`) check all of this, including that
the endpoints do not exist outside LoadTest.

## 1. Spike: 500 buyers, 100 seats

`load-tests/spike.js`: `setup()` creates the event and logs in all 500 users (not timed). Each of
the 500 VUs opens its connection, waits for the same start instant, then sends
`POST /api/orders` for 1 seat. A `409 "…try again"` (too busy) is retried with a random back-off;
`409 "sold out"` is final. `teardown()` reads Sold + Held from the database. The test fails
unless there are **exactly** 100 × 201, 400 × 409, no other answers, and Sold + Held == 100.

### Result (two runs in a row, both passed)

| | Run 1 | Run 2 |
|---|---|---|
| 201 Created | **100** | **100** |
| 409 Sold out | **400** | **400** |
| Other answers / errors | 0 | 0 |
| Client retries ("too busy") | 0 | 0 |
| DB Sold + Held | **100** | **100** |
| `POST /api/orders` p50 | 1.84 s | 1.90 s |
| `POST /api/orders` p95 | 2.14 s | 2.19 s |
| `POST /api/orders` p99 | 2.19 s | 2.24 s |
| All 500 answered within | 2.21 s | 2.26 s |

The 400 "failed" requests in k6's `http_req_failed` are the expected 409s.

All 500 requests arrive in the same few milliseconds, so most of the time is queueing: for a
thread, for one of the 80 database connections, and for the row lock on the one ticket type.
Every buyer gets a final answer in about 2 seconds, and nobody is ever sold seat 101.

### What the test found (and what changed)

The first run used the original design: **optimistic concurrency only** (`xmin` check, up to 5
quick retries on the server). It never oversold (Sold + Held was exactly 100), but:

| Before the fix | |
|---|---|
| 201 Created | 100 |
| 409 Sold out | 288 |
| Gave up after 10 client tries ("too busy") | **112** |
| Client retries | 4,154 |
| Time to final answer, p50 | **21.4 s** |

With 500 buyers on one row, each optimistic round has exactly one winner, so most buyers lose
round after round. 112 people were told "try again" over and over while seats were still left.
Two changes followed:

1. **Optimistic first, pessimistic on retry** (`BookingService.ReserveAsync`). The first attempt is
   still lock-free (the normal, quiet case). A retry means "this ticket type is hot right now",
   so it runs in a transaction that reads the rows with `SELECT … FOR UPDATE` (always in `Id`
   order, so two multi-type orders can't deadlock). The losers now queue on the lock instead of
   spinning. The `xmin` check and the `CHECK (Sold + Held <= Capacity)` constraint still apply.
   New test: `OversellTests.Reserve_BigRush_90Buyers30Seats_EveryoneGetsAFinalAnswer_NoTooBusy`.
   Side effect caught by the full test suite: with a promo code, a locked retry (ticket type,
   then promo code) and a first attempt (EF may update them the other way round) can deadlock.
   PostgreSQL aborts one of them; `OptimisticRetry` now treats a deadlock (SQLSTATE 40P01) like
   a lost race and retries it.
2. **Connection pool capped at 80** in `docker-compose.prod.yml`. Waiting for a lock holds a
   database connection; PostgreSQL allows 100 by default. Without a cap a big rush can get
   "sorry, too many clients already". With it, extra requests wait for a free connection.

One laptop-only effect: 500 brand-new TCP connections in the same millisecond made Docker
Desktop's port forwarder refuse some ("connection refused", the API never saw them). The script
therefore opens each VU's keep-alive connection before the rush, like a buyer who already has
the event page open.

## 2. Browse: `GET /api/events`, Redis on vs off

`load-tests/browse.js`: 200 VUs for 60 s, 60 % the first page and 40 % filtered pages
(category, city, search). Two modes:

- **Realistic:** each VU "reads" for 0.5–1.5 s between clicks (about 200 requests/s in total).
- **Max throughput** (`THINK=0`, 30 s): no pause, requests back to back.

Redis off = `Caching__Enabled=false` (every request goes to PostgreSQL).

| | Requests/s | Errors | p50 | p95 | p99 | max |
|---|---|---|---|---|---|---|
| Realistic, Redis **on** | 194 | 0 % | 3.7 ms | 5.3 ms | 427 ms | 489 ms |
| Realistic, Redis **off** | 196 | 0 % | 3.7 ms | 5.8 ms | 292 ms | 366 ms |
| Max, Redis **on** | **3,656** | 0 % | 52 ms | 77 ms | 93 ms | 174 ms |
| Max, Redis **off** | **2,212** | 0 % | 87 ms | 120 ms | 142 ms | 245 ms |

Reading it honestly:

- At a realistic 200 requests/s the cache makes **no visible difference**: the catalogue is
  small (18 events: the 9 demo events plus the spike events) and PostgreSQL answers from memory in a few milliseconds either way.
  The p99 outliers (~300–400 ms) appear in both modes, so they are not caused by the cache;
  most likely the start of the run (new connections, JIT) on a busy laptop.
- Flat out, the cache gives **+65 % throughput** (3,656 vs 2,212 requests/s) and about 35 %
  lower latency, because PostgreSQL is no longer the bottleneck. On a real server with a large
  catalogue and a separate database machine, the gap would be larger.

## Limits of these tests

- One machine for everything; the load generator competes with the API for CPU.
- The spike measures the reservation only, not Stripe checkout (that runs in Stripe's test mode).
- OpenTelemetry export to the Aspire dashboard stayed on (as in the prod stack), which costs a
  little CPU.
- The 500 test users stay in the prod database after a run; they can be deleted
  (emails ending in `@loadtest.local`).
