# Caching (Redis)

The public catalogue is by far the most-read part of the API: everyone browsing
`GET /api/events` and `GET /api/events/{id}`, most of whom never buy. Those answers
change only when an organizer edits something, so they are cached.

| | |
|---|---|
| Store | `IDistributedCache`: **Redis** when `ConnectionStrings:Redis` is set (dev compose, prod compose), otherwise an in-memory cache (tests, quick local runs) |
| `GET /api/events` | cached **45 s** per unique query (search, city, category, from, to, page, page size) |
| `GET /api/events/{id}` | static part cached **60 s** |
| Seat numbers | **never** served from the cache: after a hit, one small indexed query reads the live `Capacity - Sold - Held` and overwrites the cached numbers |
| Invalidation | a global **catalog version** inside every key; any saved change to an event, ticket type (name/price/capacity) or category stores a new version |
| Metrics | `ticketflow.cache.hits` / `ticketflow.cache.misses` (tag `kind` = `event-list` / `event-detail`), hits/misses logged at Debug |
| Turn off | `Caching:Enabled=false` (used to compare in the load test) |

Code: `src/TicketFlow.Infrastructure/Caching/`.

## Why a version number instead of deleting keys

A single event appears in many cached pages: every search that matches it, on every
page size. Finding and deleting all of them is error-prone. Instead, each key contains
the current version, e.g. `ticketflow:events:list:v=98e418afd8c0:<hash of the query>`.
Bumping the version makes every old key unreachable at once; they expire by themselves.

The bump happens in **one place**: `CatalogChangeInterceptor`, an EF Core interceptor that
looks at every `SaveChanges`. If the save touched an `Event`, a `Category`, or a
`TicketType` other than its seat counters, the version is bumped **after** the save
succeeded. Bookings only change `Sold`/`Held`, so they never flush the cache.

> Changes made with `ExecuteUpdate`/raw SQL bypass `SaveChanges` and therefore don't bump
> the version (the tests use exactly that to prove the cache is being used). Catalogue
> edits in the app always go through `SaveChanges`.

## When Redis is down

The cache is an optimisation, never the source of truth. Redis is configured with a 1 s
timeout and `AbortOnConnectFail=false`; if a call fails, `CatalogCache` logs a warning,
skips the cache for 30 s and the API reads PostgreSQL as usual. Tested by stopping the
`ticketflow-redis` container while the API runs: every request still answers 200.

## SignalR backplane (optional)

With several API instances behind a load balancer, each browser's SignalR connection
lives on one instance. Setting `SignalR:UseRedisBackplane=true` (plus the Redis
connection string) sends every SignalR message through Redis so all instances can reach
all browsers. A single instance doesn't need it, so it is off by default.
