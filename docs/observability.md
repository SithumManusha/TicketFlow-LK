# Observability: traces and metrics with OpenTelemetry

TicketFlow sends **traces** and **metrics** using OpenTelemetry (OTel). OTel is the standard way to do this, so any OTLP-compatible backend can receive the data. That includes the Aspire Dashboard, Jaeger, Grafana Tempo/Prometheus, Azure Monitor and Honeycomb.

- A **trace** shows one request step by step. For example, `POST api/orders` → `ReserveAsync` → 7 SQL commands, each with its own duration.
- A **metric** is a number over time, such as "orders reserved per minute" or "p95 request duration".

## Run it locally

```powershell
docker compose up -d                                  # starts db, mailpit, redis AND aspire-dashboard
dotnet run --project src/TicketFlow.Api --launch-profile http
```

Then open **http://localhost:18888** (no login needed in development).

- `appsettings.Development.json` sets `OpenTelemetry:OtlpEndpoint` to `http://localhost:4317`.
- Docker maps that port to the dashboard's OTLP receiver.

In the production-like stack (`docker-compose.prod.yml`):

- The API sends to the `aspire-dashboard` container.
- The UI is at **http://localhost:18890** and is bound to 127.0.0.1 only.

## Switched off cleanly when there is no endpoint

`Api/Observability/ObservabilitySetup.cs` only registers OpenTelemetry when one of these is set:

- `OpenTelemetry:OtlpEndpoint` (appsettings or the env var `OpenTelemetry__OtlpEndpoint`)
- `OTEL_EXPORTER_OTLP_ENDPOINT` (the standard OTel variable)

If neither is set, as in the tests, a plain `dotnet run` outside Development, or the prod stack with `OTEL_ENDPOINT=`, nothing is added. There is no exporter, no retry loop and no warning spam.

The custom counters and spans still exist in the code, but with no listener, recording them costs almost nothing.

## What is recorded

| Source | Traces | Metrics |
|---|---|---|
| ASP.NET Core | every request except `/health*` and `/hangfire*` | `http.server.request.duration`, active requests, rate-limiter leases, Kestrel connections |
| HttpClient | outgoing calls (Stripe API) | `http.client.request.duration` |
| Npgsql (EF Core uses it) | every SQL command | `db.client.commands.duration`, connection pool usage |
| StackExchange.Redis | every Redis command (catalogue cache) | – |
| Hangfire | background jobs (emails, waitlist, hold expiry) | – |
| .NET runtime | – | GC, thread pool, exceptions, JIT |
| **TicketFlow** (ours) | `ReserveAsync`, `StripeWebhook` spans | see below |

### Custom metrics (`Infrastructure/Observability/TicketFlowMetrics.cs`)

| Metric | Tags | Recorded in |
|---|---|---|
| `ticketflow.orders.reserved` | `source` = checkout / waitlist | `BookingService.ReserveAsync`, `ProcessWaitlistJob` |
| `ticketflow.reserve.concurrency_retries` | – | `OptimisticRetry` (a seat update lost a concurrency race and was retried) |
| `ticketflow.reserve.sold_out` | – | `BookingService.ReserveAsync` (409 sold out) |
| `ticketflow.payments.processed` | `outcome` = paid / refunded / free | `StripeWebhookProcessor`, free orders |
| `ticketflow.checkins` | `result` = Valid / AlreadyUsed / Invalid / WrongEvent / NotAllowed (online), or Accepted / AlreadySynced / Conflict / Rejected (offline sync); `mode` = online / offline-sync | `CheckInService`, `OfflineCheckInService` |
| `ticketflow.cache.hits` / `ticketflow.cache.misses` | `kind` = list / detail | `CatalogCache` |

### Custom spans

- **`ReserveAsync`** has these tags: `ticketflow.items`, `ticketflow.quantity`, `ticketflow.promo`, `ticketflow.result` (reserved / Conflict / Validation …) and `ticketflow.order_id`. Its SQL commands, including any retries, show up as child spans.
- **`StripeWebhook`** has these tags: `stripe.event_id`, `stripe.event_type` and `ticketflow.outcome` (Processed / Duplicate / Ignored).

## Design notes

- **Static `Meter` and `ActivitySource`.** This is the pattern .NET recommends. Any class can record without dependency injection, and the cost is close to zero when nobody listens.
- **One shared Redis connection.** `CachingSetup` registers a single `IConnectionMultiplexer`, so the Redis instrumentation can attach to the same connection the cache uses.
- **Hangfire polling is hidden.** Hangfire polls its PostgreSQL queue every few seconds, and each poll would appear as a one-span "trace". `DropOrphanDatabaseSpansProcessor` marks SQL spans *with no parent* as not recorded. SQL inside a request or job is always kept.
- **Tests.** `tests/TicketFlow.IntegrationTests/Observability/TelemetryTests.cs` attaches .NET's own `MeterListener` / `ActivityListener` and checks two things:
  - 6 concurrent buyers for 2 seats record ≥2 `orders.reserved` and ≥4 `reserve.sold_out`, plus a `ReserveAsync` span for each created order.
  - A forged QR scan is counted as `checkins{result=Invalid}`.

  The test host has no OTLP endpoint, so the whole suite also shows the app works with telemetry switched off.

## Screenshots

![Reservation trace in Aspire](screenshots/20-aspire-trace.png)

![Custom metric in Aspire](screenshots/21-aspire-metrics.png)

## Production notes

- The dashboard here runs with anonymous access. That is fine on localhost, never on a public server.
- In the cloud, point `OTEL_EXPORTER_OTLP_ENDPOINT` at your provider instead, for example Azure Monitor via an OTel collector or Grafana Cloud.
- Sampling is "everything" (good for development). At high traffic, add a ratio sampler (`SetSampler(new TraceIdRatioBasedSampler(0.1))`).
