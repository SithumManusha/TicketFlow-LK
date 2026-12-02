# TicketFlow LK

<!-- CI badge: replace <owner>/<repo> after pushing to GitHub -->
[![CI](https://github.com/<owner>/<repo>/actions/workflows/ci.yml/badge.svg)](https://github.com/<owner>/<repo>/actions/workflows/ci.yml)

Event ticketing for Sri Lanka: browse events, reserve seats (10-minute holds), pay with
Stripe (test mode), get e-tickets with HMAC-signed QR codes by email, and scan them at the gate.
Organizers manage events, see live sales and check-ins, and export attendee lists.

![Home](docs/screenshots/01-home.png)

## Highlights

- **No overselling under load**: optimistic concurrency on PostgreSQL `xmin` with retries, a
  `CHECK` constraint as a safety net, and integration tests that fire 50 parallel buyers at 5 seats
  ([docs/concurrency.md](docs/concurrency.md)).
- **Idempotent Stripe webhooks**: signature-verified raw body, at-least-once delivery handled with an
  event-id table in the same transaction; late payments are re-held or refunded.
- **Tickets**: one per seat, QR payload `TF1.{id}.{HMAC}` verified in constant time; one-time gate
  check-in enforced by a unique index; PDF tickets (QuestPDF) emailed by a background job.
- **Live updates** with SignalR (seats left, check-in counter); **background jobs** with Hangfire
  (hold expiry, ticket emails, reminders).
- **Hardening**: rate limiting, health checks, security headers, JSON logs, secrets only from
  user-secrets / environment variables.

## Tech stack

| | |
|---|---|
| API | ASP.NET Core 8, EF Core 8 + Npgsql, ASP.NET Core Identity + JWT (refresh-token rotation), FluentValidation, SignalR, Hangfire, Serilog, Stripe.net, MailKit, QuestPDF, QRCoder |
| Web | React 18, TypeScript, Vite, Tailwind CSS 4, TanStack Query, React Router, Recharts, html5-qrcode |
| Data | PostgreSQL 16 (Docker), Mailpit for local email |
| Tests | xUnit, FluentAssertions, Testcontainers (real PostgreSQL), WebApplicationFactory |

Clean-architecture layout: `src/TicketFlow.Domain` (rules) ← `Application` (use cases, DTOs,
validators, interfaces) ← `Infrastructure` (EF Core, Stripe, email, jobs) ← `Api` (controllers, hubs).

## Run it locally (Windows)

Prerequisites: .NET 8 SDK, Node 20+, Docker Desktop.

```powershell
docker compose up -d                                   # PostgreSQL :5433 + Mailpit :8025
dotnet tool restore
dotnet ef database update --project src/TicketFlow.Infrastructure --startup-project src/TicketFlow.Api
dotnet run --project src/TicketFlow.Api --launch-profile http   # http://localhost:5107/swagger
cd web; npm install; npm run dev                       # http://localhost:5173
```

Secrets for development go in user-secrets (see [docs/configuration.md](docs/configuration.md)):
`ConnectionStrings:Default`, `Jwt:Key`, `Qr:SigningKey`, optional `Seed:*` and `Stripe:*`.

## Tests

```powershell
dotnet test                       # unit + integration (Docker must be running)
./coverage.ps1                    # with a coverage report
```

See [docs/testing.md](docs/testing.md). CI runs the same on every push
([.github/workflows/ci.yml](.github/workflows/ci.yml)).

## Docs

- [docs/configuration.md](docs/configuration.md) – settings, secrets, environment variables
- [docs/testing.md](docs/testing.md) – unit vs integration tests, coverage
- [docs/concurrency.md](docs/concurrency.md) – race conditions and how TicketFlow avoids overselling
- [docs/deployment.md](docs/deployment.md) – Docker images, production compose, cloud options
- [docs/screenshots](docs/screenshots) – UI screenshots
