# Configuration

TicketFlow reads settings from (later wins): `appsettings.json` → `appsettings.{Environment}.json`
→ **user-secrets** (Development only) → **environment variables**.

Secrets are **never** in `appsettings*.json` or git:
- Development: `dotnet user-secrets set "<Key>" "<value>" --project src/TicketFlow.Api`
- Containers / cloud: environment variables. A `:` in a key becomes `__` (two underscores),
  e.g. `Jwt:Key` → `Jwt__Key`.

`ASPNETCORE_ENVIRONMENT` = `Development` (local), `Production` (servers), `Testing` (integration tests only).

## Required

| Key (env var) | What | Example / how to generate |
|---|---|---|
| `ConnectionStrings__Default` | PostgreSQL connection string | `Host=db;Port=5432;Database=ticketflow;Username=ticketflow;Password=...` |
| `Jwt__Key` | Secret that signs login tokens (≥ 32 bytes). Changing it logs everyone out. | `[Convert]::ToBase64String((1..64 \| % { Get-Random -Max 256 }))` or `openssl rand -base64 64` |
| `Qr__SigningKey` | Base64 of ≥ 32 random bytes; signs ticket QR codes. **Changing it invalidates every ticket already issued.** | `openssl rand -base64 32` |
| `Cors__AllowedOrigins__0` | URL of the web app (more: `__1`, `__2`) | `https://tickets.example.lk` |
| `Email__Host`, `Email__Port` | SMTP server | `smtp.sendgrid.net`, `587` |
| `Email__FromAddress`, `Email__FromName` | Sender | `no-reply@example.lk`, `TicketFlow LK` |
| `Email__ApiBaseUrl` | Public URL of the API (used in email links) | `https://api.example.lk` |

## Payments (optional: without them the app runs and checkout answers 503)

| Key | What |
|---|---|
| `Stripe__SecretKey` | `sk_test_...` (test mode) / `sk_live_...` |
| `Stripe__WebhookSecret` | `whsec_...` from the Stripe dashboard webhook (or `stripe listen` locally) |
| `Stripe__SuccessUrl` | `https://<web>/checkout/success?orderId={ORDER_ID}` |
| `Stripe__CancelUrl` | `https://<web>/checkout/cancel?orderId={ORDER_ID}` |
| `Stripe__Currency` | `lkr` (default) |

Stripe webhook URL to register: `https://<api>/api/webhooks/stripe`, events
`checkout.session.completed` and `checkout.session.expired`.

## Optional

| Key | Default | What |
|---|---|---|
| `Seed__AdminEmail`, `Seed__AdminPassword` | (none) | Creates/updates the first Admin account at startup. |
| `Seed__OrganizerPassword` | (none) | Development demo organizer (only used in Development, or when `SEED_DEMO=true`). |
| `SEED_DEMO` | `false` | Production: also create the demo organizer + events (for a showcase deployment). |
| `Hangfire__Enabled` | `true` | Background jobs (hold expiry, ticket emails, reminders). Keep on in production. |
| `RateLimiting__Enabled` | `true` | Login/register/refresh per IP, orders/check-in per user. |
| `RateLimiting__LoginPerMinute` | `5` (20 in Development) | |
| `RateLimiting__RegisterPerMinute` | `5` (20 in Development) | |
| `Security__TrustForwardedHeaders` | `false` | Set `true` ONLY behind a proxy/load balancer you control (Azure App Service, nginx): then the real client IP and https scheme come from `X-Forwarded-For/-Proto`. If `true` without a proxy, clients could fake their IP to dodge rate limits. |
| `Jwt__ExpiryMinutes` | `60` | Access token lifetime. |

## Health checks

- `GET /health/live` → 200 if the process runs (no dependencies checked).
- `GET /health/ready` → 200 if PostgreSQL answers, 503 otherwise. JSON body, no secrets.

## Security behaviour by environment

| | Development | Production |
|---|---|---|
| Swagger UI `/swagger` | on | **off** |
| Hangfire dashboard `/hangfire` | on (localhost only) | **off** |
| HSTS header | off | on (1 year) |
| Logs | readable text | JSON lines (`RenderedCompactJsonFormatter`) |
| Demo data seeder | on (if `Seed:OrganizerPassword` set) | off (unless `SEED_DEMO=true`) |
| Error responses | ProblemDetails, never exception text | same |

Every response has `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`,
`Referrer-Policy: no-referrer` and a `Content-Security-Policy` (`default-src 'none'` for the API).
Request bodies are limited to 1 MB (image upload: 10 MB, of which 2 MB is the image limit).
