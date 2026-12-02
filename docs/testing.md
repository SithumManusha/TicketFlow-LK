# Testing TicketFlow LK

There are two test projects and one browser-free frontend check.

| Project | What it tests | Needs | Time |
|---|---|---|---|
| `tests/TicketFlow.UnitTests` | Domain rules (events, tickets, orders, payments), validators, QR signing, small Infrastructure classes. No database, no web server. | .NET 8 SDK | ~1 s |
| `tests/TicketFlow.IntegrationTests` | The whole API in memory (`WebApplicationFactory`) against a **real PostgreSQL 16 in Docker** (Testcontainers): HTTP endpoints, concurrency (no overselling), Stripe webhooks, check-in, SignalR, background jobs. | .NET 8 SDK **and Docker Desktop running** | ~15-25 s |
| `web` | TypeScript type-check + production build + lint | Node 20+ | ~5 s |

## Run them

```powershell
# Everything (Docker must be running for the integration tests)
dotnet test

# Only the fast unit tests (no Docker)
dotnet test tests/TicketFlow.UnitTests

# Only the integration tests
dotnet test tests/TicketFlow.IntegrationTests

# One test class or one test, by name
dotnet test --filter "FullyQualifiedName~OversellTests"
dotnet test --filter "FullyQualifiedName~Reserve_50ParallelBuyers_5Seats_ExactlyFiveSucceed"

# Frontend
cd web; npm run lint; npm run build
```

If Docker Desktop is stuck on "starting", run `C:\Users\VICTUS\fix-docker.ps1` (it clears stale
socket files that Docker leaves after a crash/sleep).

## Code coverage

```powershell
./coverage.ps1            # unit + integration (Docker needed)
./coverage.ps1 -UnitOnly  # unit tests only
```

Open `coverage-report/index.html` in a browser. `coverage-report/` and `TestResults/` are git-ignored.
Generated EF migrations and the development demo seeder are excluded from the numbers.

Line coverage (Day 21):

| Assembly | Before | After |
|---|---|---|
| TicketFlow.Domain | 90.4% | 96.6% |
| TicketFlow.Application | 73.4% | 97.4% |
| TicketFlow.Infrastructure | 61.7% | 83.8% |
| TicketFlow.Api | 47.0% | 80.1% |
| **Total** | **63.9%** | **85.8%** (branches 78.8%) |

What is deliberately not covered: the real Stripe HTTP calls (tests use `FakePaymentGateway`),
real SMTP (tests use `CapturingEmailSender`), the Hangfire server wiring (tests run job classes
directly), and the 500-error branch of `GlobalExceptionHandler`.

## How the integration tests work

- `TicketFlowApiFactory` starts one `postgres:16` container per test run, applies the EF
  migrations, and starts the API with `ASPNETCORE_ENVIRONMENT=Testing`:
  - user-secrets are not loaded and the demo seeder does not run;
  - a random JWT key, QR signing key and Stripe webhook secret are generated per run;
  - Stripe, email and the background-job queue are replaced by recording fakes
    (`factory.Payments`, `factory.Emails`, `factory.Jobs`);
  - Hangfire is disabled (`Hangfire:Enabled=false`); job tests resolve the job class from a
    DI scope and call `RunAsync` themselves.
- All test classes share that factory through the `[Collection(ApiCollection.Name)]` fixture, so
  the container starts once. Each test creates its own users/events with unique names, so tests
  don't depend on each other's data.
- Webhook tests sign their fake Stripe events exactly like Stripe (`t=...,v1=HMAC-SHA256`), so the
  real signature check runs.
- Concurrency tests open a "start gate" (`TaskCompletionSource`) so 50 buyers really hit the
  database at the same moment, each in its own DI scope (= its own connection), like real requests.

## Writing a new test

- Pure rule (no database)? Add it to `TicketFlow.UnitTests` next to similar tests.
- Needs the database or HTTP? Add a class to `TicketFlow.IntegrationTests` with
  `[Collection(ApiCollection.Name)]`, take `TicketFlowApiFactory` in the constructor, and use the
  helpers in `Infrastructure/TestData.cs` and `Infrastructure/ApiClients.cs`
  (`CreateLoggedInClientAsync(Roles.Organizer)`, `CreatePublishedEventAsync(capacity)`,
  `IssuePaidTicketsAsync(...)`, ...).
