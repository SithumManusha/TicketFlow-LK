# TicketFlow LK

<!-- CI badge: replace <owner>/<repo> after pushing to GitHub -->
[![CI](https://github.com/<owner>/<repo>/actions/workflows/ci.yml/badge.svg)](https://github.com/<owner>/<repo>/actions/workflows/ci.yml)

Event ticketing for Sri Lanka: browse events, reserve seats (10-minute holds), pay with
Stripe (test mode), get e-tickets with HMAC-signed QR codes by email, and scan them at the gate,
even offline. Organizers manage events, promo codes and gate staff, and watch live sales and
check-ins. The web app speaks English, සිංහල and தமிழ்.

![Home](docs/screenshots/01-home.png)

## Features

**For buyers**
- Search and filter events (category, city, text); live "seats left" counts over SignalR.
- Reserve up to 10 seats, held for 10 minutes; pay with Stripe Checkout (test mode).
- **Promo codes** (percent or fixed amount, max uses, validity window) shown on the order.
- **Wallet tickets**: one QR per seat, PDF tickets by email, transfer a ticket to a friend.
- **Waitlist** for sold-out ticket types: when seats come back, the first person in line gets a
  timed offer (15 minutes) before it moves on.
- English / Sinhala / Tamil UI with locale formatting for dates and LKR
  ([docs/i18n.md](docs/i18n.md)); light and dark theme; installable PWA.

**For organizers and gate staff**
- Event editor with ticket types, cover image, publishing and cancelling.
- Sales dashboard: revenue, sold per day chart, per-type table, attendee search, CSV export.
- **Gate scanner** (phone camera or typed code) with a live check-in counter.
- **Offline scanner**: downloads a hash manifest, validates locally, queues scans in IndexedDB
  and syncs later; the earliest scan wins ([docs/offline-scanner.md](docs/offline-scanner.md)).

**Engineering**
- **No overselling**: optimistic concurrency on PostgreSQL `xmin`, row-locked retries under a
  rush, and a `CHECK` constraint as a safety net ([docs/concurrency.md](docs/concurrency.md)).
- **Load tested with k6**: 500 buyers for 100 seats → exactly 100 × 201 and 400 × 409, DB
  agrees; event list served at ~3,600 requests/s with Redis on a laptop
  ([docs/load-test.md](docs/load-test.md)).
- **Redis catalogue cache** with versioned keys; live seat counts never come from the cache
  ([docs/caching.md](docs/caching.md)).
- **OpenTelemetry** traces and metrics (custom spans and counters) in the Aspire dashboard
  ([docs/observability.md](docs/observability.md)).
- **Idempotent Stripe webhooks**, Hangfire jobs (hold expiry, ticket emails, reminders, waitlist),
  rate limiting, health checks, security headers, JSON logs, secrets only from user-secrets /
  environment variables.

## Screenshots

| | |
|---|---|
| ![Dark mode](docs/screenshots/02-home-dark.png) Dark mode | ![Event detail](docs/screenshots/03-event-detail.png) Event detail with live seats |
| ![Wallet tickets](docs/screenshots/04-wallet-tickets.png) Wallet tickets | ![Waitlist offer](docs/screenshots/05-waitlist-offer.png) Waitlist offer with countdown |
| ![Promo at checkout](docs/screenshots/06-promo-checkout.png) Promo code at checkout | ![Organizer dashboard](docs/screenshots/09-organizer-dashboard.png) Organizer dashboard |
| ![Scanner online](docs/screenshots/07-scanner-online.png) Gate scanner, online | ![Scanner offline](docs/screenshots/08-scanner-offline.png) Gate scanner, offline queue |
| ![Aspire trace](docs/screenshots/20-aspire-trace.png) A reservation trace in Aspire | ![Sinhala UI](docs/screenshots/22-sinhala-home.png) Sinhala UI |

## Architecture

```mermaid
flowchart LR
    Browser["React SPA / PWA<br/>(i18n, offline scanner:<br/>IndexedDB queue)"] -- "REST + JWT" --> API
    Browser -- "SignalR" --> API
    Stripe["Stripe (test mode)"] -- "webhooks" --> API
    subgraph Server
      API["ASP.NET Core 8 API<br/>controllers · hubs · rate limits"]
      Jobs["Hangfire jobs<br/>holds · emails · waitlist"]
    end
    API --> PG[("PostgreSQL 16<br/>source of truth")]
    Jobs --> PG
    API -- "catalogue cache" --> Redis[("Redis")]
    API -- "OTLP traces + metrics" --> Aspire["Aspire dashboard"]
    Jobs -- "SMTP" --> Mail["Mailpit / SMTP"]
```

Clean-architecture layout: `src/TicketFlow.Domain` (rules) ← `Application` (use cases, DTOs,
validators, interfaces) ← `Infrastructure` (EF Core, Redis, Stripe, email, jobs, telemetry) ←
`Api` (controllers, hubs). PostgreSQL is always the source of truth: Redis only caches the public
catalogue, and the offline scanner's decisions are re-checked by the server when it syncs.

## Tech stack

| | |
|---|---|
| API | ASP.NET Core 8, EF Core 8 + Npgsql, ASP.NET Core Identity + JWT (refresh-token rotation), FluentValidation, SignalR, Hangfire, Serilog, OpenTelemetry, StackExchange.Redis, Stripe.net, MailKit, QuestPDF, QRCoder |
| Web | React 18, TypeScript, Vite, Tailwind CSS 4, TanStack Query, React Router, react-i18next, Recharts, html5-qrcode, vite-plugin-pwa |
| Data | PostgreSQL 16, Redis 7 (Docker), Mailpit for local email |
| Ops | Docker Compose (dev and production-like), Aspire dashboard, GitHub Actions CI, k6 |
| Tests | xUnit, FluentAssertions, Testcontainers (real PostgreSQL), WebApplicationFactory |

## Run it locally (Windows)

Prerequisites: .NET 8 SDK, Node 20+, Docker Desktop.

```powershell
docker compose up -d                                   # PostgreSQL :5433, Redis, Mailpit :8025, Aspire :18888
dotnet tool restore
dotnet ef database update --project src/TicketFlow.Infrastructure --startup-project src/TicketFlow.Api
dotnet run --project src/TicketFlow.Api --launch-profile http   # http://localhost:5107/swagger
cd web; npm install; npm run dev                       # http://localhost:5173
```

Secrets for development go in user-secrets (see [docs/configuration.md](docs/configuration.md)):
`ConnectionStrings:Default`, `Jwt:Key`, `Qr:SigningKey`, optional `Seed:*` and `Stripe:*`.

Production-like stack (everything in containers): see [docs/deployment.md](docs/deployment.md).

## Tests

```powershell
dotnet test                       # unit + integration (Docker must be running)
./coverage.ps1                    # with a coverage report
cd web; npm run lint; npm run build
powershell -ExecutionPolicy Bypass -File load-tests\run.ps1    # k6 load tests (prod stack)
```

See [docs/testing.md](docs/testing.md). CI runs the .NET and web checks on every push
([.github/workflows/ci.yml](.github/workflows/ci.yml)).

## Docs

- [docs/configuration.md](docs/configuration.md) – settings, secrets, environment variables
- [docs/testing.md](docs/testing.md) – unit vs integration tests, coverage
- [docs/concurrency.md](docs/concurrency.md) – race conditions and how TicketFlow avoids overselling
- [docs/load-test.md](docs/load-test.md) – k6 spike and browse tests, laptop numbers
- [docs/caching.md](docs/caching.md) – Redis catalogue cache
- [docs/offline-scanner.md](docs/offline-scanner.md) – offline gate scanning and sync rules
- [docs/observability.md](docs/observability.md) – OpenTelemetry and the Aspire dashboard
- [docs/i18n.md](docs/i18n.md) – English, Sinhala and Tamil (machine-drafted, needs native review)
- [docs/deployment.md](docs/deployment.md) – Docker images, production compose, cloud options
