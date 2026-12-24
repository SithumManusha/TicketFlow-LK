# Deployment

TicketFlow ships as two Docker images plus PostgreSQL:

| Piece | Built from | Runs as |
|---|---|---|
| API | `src/TicketFlow.Api/Dockerfile` (target `runtime`) | ASP.NET Core 8 on port 8080, non-root user, `HEALTHCHECK` on `/health/live` |
| Migrations | same Dockerfile, target `migrator` | one-off EF Core **migrations bundle** (`efbundle --connection ...`), then exits |
| Web | `web/Dockerfile` (`--build-arg VITE_API_URL=https://<api>`) | nginx (unprivileged) on port 8080 serving the React build, SPA fallback, gzip, long cache for `/assets` |
| Database | `postgres:16` (or a managed PostgreSQL 16) | |

Configuration is environment variables only: see [configuration.md](configuration.md).

## Why a migrations bundle (and not "migrate on startup")

`dotnet ef migrations bundle` packs all EF migrations into one executable. We run it as its own
step before starting the API:

- It runs **once**, even if you start several API instances (each instance migrating at startup can
  race and apply the same migration twice).
- A failed migration is a failed deployment step you can see and fix; the API never starts against a
  half-migrated schema.
- The API's database user doesn't need permission to change the schema.
- It needs no .NET SDK on the server (the bundle is self-contained apart from the .NET runtime).

## Try the production stack locally

```powershell
Copy-Item .env.prod.example .env.prod     # then put real random values in it (see the file)
docker compose -f docker-compose.prod.yml --env-file .env.prod up -d --build
# web http://localhost:8081 · api http://localhost:8082/health/ready · mailpit http://localhost:8026
docker compose -f docker-compose.prod.yml --env-file .env.prod down        # add -v to delete the data too
```

Order of startup: `db` (healthy) → `migrate` (must exit 0) → `api` → `web`.

## Cheap / free hosting options

| Option | API | Database | Web | Notes |
|---|---|---|---|---|
| **Azure (student credit)** | App Service for Containers (B1) | Azure Database for PostgreSQL Flexible Server (B1ms) | Azure Static Web Apps (free) | Uses the **Azure for Students** $100 credit (no card). Path described step by step below. |
| Render | Web Service (Docker) | Render PostgreSQL | Static Site | Free tier sleeps after inactivity; free Postgres expires after a period. |
| Railway | Docker service | Railway PostgreSQL plugin | Docker service or static | Small monthly trial credit. |
| Fly.io | Fly Machines (Docker) | Fly Postgres / Neon / Supabase | Fly or Netlify | Generous free allowances for small apps; card required. |
| Frontend only | — | — | Vercel / Netlify / Cloudflare Pages | Build `web` with `VITE_API_URL` set; add an SPA rewrite to `index.html`. |

Whatever you choose: HTTPS is terminated by the platform, so set
`Security__TrustForwardedHeaders=true` on the API (only when it really sits behind that proxy).

## Step by step: Render + Neon (free)

`render.yaml` describes the website (static site) and the API (Docker). The database is on Neon,
because Render's free PostgreSQL expires after 30 days.

1. Neon: create a project (PostgreSQL 16, Singapore) and copy its connection string (`postgresql://...`).
2. Render: **New > Blueprint**, pick this repo, and fill in the values it asks for:
   - `DATABASE_URL`: the Neon connection string.
   - `Seed__AdminEmail`, `Seed__AdminPassword`, `Seed__OrganizerPassword`: logins you choose
     (8+ characters, upper and lower case, a digit).
   - `Email__*` and `Stripe__*`: may be left empty at first. Without email nobody can confirm a new account;
     without Stripe, checkout answers 503.
3. The site is at https://ticketflow-lk.onrender.com and the API at https://ticketflow-lk-api.onrender.com.
   If Render gives a service another name, change the URLs in `render.yaml` to match.

Limits of the free plan: the API sleeps after 15 idle minutes (the next visit takes about a minute, and
background jobs pause meanwhile), uploaded images are lost on restart (demo covers are put back), and SMTP
ports 25, 465 and 587 are blocked, so use an email provider that offers port 2525.

## Step by step: Azure (Azure for Students)

Nothing here has been created yet. You need an Azure account (https://azure.microsoft.com/free/students),
the Azure CLI (`winget install Microsoft.AzureCLI`) and Docker. Region suggestion: Southeast Asia
(closest to Sri Lanka). Replace `tflk` with your own short unique name.

### 1. Resource group and container registry

```powershell
az login
az group create --name tflk-rg --location southeastasia
az acr create --resource-group tflk-rg --name tflkacr --sku Basic
az acr login --name tflkacr
```

### 2. PostgreSQL Flexible Server

```powershell
az postgres flexible-server create --resource-group tflk-rg --name tflk-db `
  --tier Burstable --sku-name Standard_B1ms --storage-size 32 --version 16 `
  --admin-user tfadmin --admin-password "<strong password>" --public-access 0.0.0.0
az postgres flexible-server db create --resource-group tflk-rg --server-name tflk-db --database-name ticketflow
```

`--public-access 0.0.0.0` allows Azure services (App Service) to connect. Connection string:
`Host=tflk-db.postgres.database.azure.com;Database=ticketflow;Username=tfadmin;Password=...;SSL Mode=Require`.

### 3. Build and push the images

```powershell
docker build -f src/TicketFlow.Api/Dockerfile --target runtime  -t tflkacr.azurecr.io/ticketflow-api:1 .
docker build -f src/TicketFlow.Api/Dockerfile --target migrator -t tflkacr.azurecr.io/ticketflow-migrator:1 .
docker push tflkacr.azurecr.io/ticketflow-api:1
docker push tflkacr.azurecr.io/ticketflow-migrator:1
```

### 4. Run the migrations (once per release)

Run the migrator image anywhere that can reach the database, e.g. from your laptop:

```powershell
docker run --rm -e ConnectionStrings__Default="<connection string>" tflkacr.azurecr.io/ticketflow-migrator:1
```

(Your IP must be allowed: `az postgres flexible-server firewall-rule create ... --start-ip-address <your ip> --end-ip-address <your ip>`.)
Alternatively run it as an Azure Container Apps **job**.

### 5. API on App Service

```powershell
az appservice plan create --resource-group tflk-rg --name tflk-plan --is-linux --sku B1
az webapp create --resource-group tflk-rg --plan tflk-plan --name tflk-api `
  --deployment-container-image-name tflkacr.azurecr.io/ticketflow-api:1
az webapp config appsettings set --resource-group tflk-rg --name tflk-api --settings `
  WEBSITES_PORT=8080 `
  ASPNETCORE_ENVIRONMENT=Production `
  Security__TrustForwardedHeaders=true `
  "ConnectionStrings__Default=<connection string>" `
  "Jwt__Key=<random base64 64 bytes>" `
  "Qr__SigningKey=<random base64 32 bytes>" `
  "Cors__AllowedOrigins__0=https://<your static web app>.azurestaticapps.net" `
  "Email__Host=<smtp host>" Email__Port=587 "Email__FromAddress=no-reply@<your domain>" `
  "Email__ApiBaseUrl=https://tflk-api.azurewebsites.net" `
  "Stripe__SecretKey=sk_test_..." "Stripe__WebhookSecret=whsec_..." `
  "Stripe__SuccessUrl=https://<web>/checkout/success?orderId={ORDER_ID}" `
  "Stripe__CancelUrl=https://<web>/checkout/cancel?orderId={ORDER_ID}" `
  "Seed__AdminEmail=<you>" "Seed__AdminPassword=<strong password>"
az webapp config set --resource-group tflk-rg --name tflk-api --always-on true --web-sockets-enabled true
az webapp update --resource-group tflk-rg --name tflk-api --https-only true
```

- `--web-sockets-enabled true`: SignalR (live seats) uses WebSockets.
- `--always-on true`: keeps Hangfire's background jobs running.
- Health check: Portal → App Service → Monitoring → Health check → path `/health/ready`.
- Let App Service pull from the registry: enable the web app's managed identity and grant it `AcrPull`
  on `tflkacr` (Portal → Deployment Center), or use the registry admin credentials.
- Uploaded event images live on the container's disk: enable persistent storage
  (`WEBSITES_ENABLE_APP_SERVICE_STORAGE=true` and mount `/app/wwwroot/uploads`), or move uploads to
  Azure Blob Storage (swap `LocalFileStorage` for a Blob implementation of `IFileStorage`).

Secrets can also live in **Azure Key Vault** and be referenced from app settings
(`@Microsoft.KeyVault(SecretUri=...)`) instead of being pasted in.

### 6. Web on Azure Static Web Apps (free)

Static Web Apps builds from GitHub. In the Portal create a Static Web App linked to the repo with:
app location `web`, output location `dist`, and an environment variable
`VITE_API_URL=https://tflk-api.azurewebsites.net` for the build. Add `web/staticwebapp.config.json`
with a navigation fallback so `/events/123` works on reload:

```json
{ "navigationFallback": { "rewrite": "/index.html", "exclude": ["/assets/*", "/*.png", "/*.svg", "/manifest.webmanifest"] } }
```

### 7. Stripe webhook

Stripe Dashboard (test mode) → Developers → Webhooks → Add endpoint:
- URL: `https://tflk-api.azurewebsites.net/api/webhooks/stripe`
- Events: `checkout.session.completed`, `checkout.session.expired`
- Copy the signing secret (`whsec_...`) into `Stripe__WebhookSecret` and restart the app.

Test with a test card (`4242 4242 4242 4242`, any future date, any CVC).

### 8. Costs and cleanup

B1 App Service + B1ms PostgreSQL ≈ USD 25-30/month, covered by student credit for a few months.
Delete everything when done: `az group delete --name tflk-rg`.
