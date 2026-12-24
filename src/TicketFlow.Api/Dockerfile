# syntax=docker/dockerfile:1
# TicketFlow API image. Build from the REPO ROOT (the build needs several projects):
#   docker build -f src/TicketFlow.Api/Dockerfile --target runtime -t ticketflow-api .
#
# Multi-stage build: the big SDK image (~800 MB) compiles the code, and only the
# compiled output is copied into the small ASP.NET runtime image we actually run.
# Three final targets:
#   runtime            -> the API
#   migrator           -> a one-off "EF migrations bundle" that updates the database schema
#   hosted   (default) -> migrate, then run the API, for free hosts with no separate
#                         release step (Render builds the last stage of a Dockerfile)

# ---------------------------------------------------------------- build
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copy only the project files first and restore. Docker caches this layer, so
# packages are re-downloaded only when a .csproj changes, not on every code change.
COPY src/TicketFlow.Domain/TicketFlow.Domain.csproj src/TicketFlow.Domain/
COPY src/TicketFlow.Application/TicketFlow.Application.csproj src/TicketFlow.Application/
COPY src/TicketFlow.Infrastructure/TicketFlow.Infrastructure.csproj src/TicketFlow.Infrastructure/
COPY src/TicketFlow.Api/TicketFlow.Api.csproj src/TicketFlow.Api/
RUN dotnet restore src/TicketFlow.Api/TicketFlow.Api.csproj

# Now the source code.
COPY src/ src/
RUN dotnet publish src/TicketFlow.Api/TicketFlow.Api.csproj \
    --configuration Release --no-restore --output /app/publish /p:UseAppHost=false

# ---------------------------------------------------------------- migrations bundle
# "dotnet ef migrations bundle" packs all migrations into ONE executable (efbundle).
# Running it applies any migrations the database doesn't have yet, then exits.
# We run it as a separate one-off container BEFORE the API starts, instead of letting
# the API migrate itself at startup: with several API instances starting at once,
# "migrate on startup" can run the same migration twice; a bundle runs exactly once,
# its failure is visible on its own, and the API never needs schema-changing rights.
FROM build AS bundle
COPY .config/dotnet-tools.json .config/
RUN dotnet tool restore
RUN dotnet ef migrations bundle \
    --project src/TicketFlow.Infrastructure \
    --startup-project src/TicketFlow.Infrastructure \
    --configuration Release --output /app/efbundle --verbose

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS migrator
WORKDIR /app
COPY --from=bundle /app/efbundle .
USER app
# The connection string comes from the environment (never baked into the image).
ENTRYPOINT ["sh", "-c", "./efbundle --connection \"$ConnectionStrings__Default\""]

# ---------------------------------------------------------------- runtime
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

# curl: for the HEALTHCHECK below. Fonts: QuestPDF draws the ticket PDFs with system
# fonts; fonts-noto-core includes Noto Sans Sinhala and Noto Sans Tamil so names in
# those scripts print correctly (DejaVu is the general fallback).
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl fontconfig fonts-dejavu-core fonts-noto-core \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .

# Folders the app writes to, owned by the non-root "app" user (built into the
# Microsoft images): uploaded event images and ASP.NET data-protection keys
# (these sign email-confirmation tokens; mount a volume so they survive restarts).
RUN mkdir -p /app/wwwroot/uploads /home/app/.aspnet/DataProtection-Keys \
    && chown -R app:app /app/wwwroot /home/app/.aspnet

# Never run as root: if the app is ever compromised, the attacker isn't root in the container.
USER app

ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_RUNNING_IN_CONTAINER=true
EXPOSE 8080

# Docker (and some hosts) call this to know the container is alive.
HEALTHCHECK --interval=30s --timeout=3s --start-period=20s --retries=3 \
    CMD curl --fail --silent http://localhost:8080/health/live || exit 1

ENTRYPOINT ["dotnet", "TicketFlow.Api.dll"]

# ---------------------------------------------------------------- hosted (Render free tier)
# One instance only, so migrating right before the start is safe here.
FROM runtime AS hosted
COPY --from=bundle /app/efbundle /app/efbundle
COPY src/TicketFlow.Api/start-hosted.sh /app/start-hosted.sh
ENTRYPOINT ["sh", "/app/start-hosted.sh"]
