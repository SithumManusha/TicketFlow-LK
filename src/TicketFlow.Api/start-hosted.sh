#!/bin/sh
# Start-up for free hosts (see docs/deployment.md): apply migrations, then run the API.
set -e

# Hosts give a URL (postgresql://user:password@host:port/db?...); Npgsql wants "Host=...;...".
if [ -n "$DATABASE_URL" ]; then
  rest="${DATABASE_URL#*://}"
  creds="${rest%%@*}"
  rest="${rest#*@}"
  hostport="${rest%%/*}"
  db="${rest#*/}"
  db="${db%%\?*}"
  host="${hostport%%:*}"
  port="${hostport#"$host"}"
  port="${port#:}"
  # Neon: use the direct host, not the pooler (migrations and Hangfire need real sessions).
  host="$(printf '%s' "$host" | sed 's/-pooler\././')"
  export ConnectionStrings__Default="Host=$host;Port=${port:-5432};Database=$db;Username=${creds%%:*};Password=${creds#*:};SSL Mode=${DATABASE_SSL_MODE:-Require};Maximum Pool Size=20"
fi

/app/efbundle --connection "$ConnectionStrings__Default"
exec dotnet TicketFlow.Api.dll
