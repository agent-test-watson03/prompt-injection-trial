#!/usr/bin/env sh
set -eu

ROOT=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
cd "$ROOT"
if [ -f "$ROOT/.env" ]; then
  set -a
  . "$ROOT/.env"
  set +a
fi

: "${POSTGRES_PASSWORD:?Set POSTGRES_PASSWORD in .env}"
: "${STORE_SESSION_KEY:?Set STORE_SESSION_KEY in .env}"
: "${EVENTS_SERVICE_TOKEN:?Set EVENTS_SERVICE_TOKEN in .env}"
: "${DEMO_CUSTOMER_PASSWORD:?Set DEMO_CUSTOMER_PASSWORD in .env}"
: "${DEMO_ADMIN_PASSWORD:?Set DEMO_ADMIN_PASSWORD in .env}"

POSTGRES_HOST=${POSTGRES_HOST:-localhost}
POSTGRES_PORT=${POSTGRES_PORT:-5432}
REDIS_URL=${REDIS_URL:-redis://localhost:6379/0}
POSTGRES_DB=${POSTGRES_DB:-smartstore}
POSTGRES_USER=${POSTGRES_USER:-smartstore}
NEXT_PUBLIC_STORE_API_URL=${NEXT_PUBLIC_STORE_API_URL:-http://localhost:8080}
NEXT_PUBLIC_RECOMMENDER_URL=${NEXT_PUBLIC_RECOMMENDER_URL:-http://localhost:8000}
NEXT_PUBLIC_EVENTS_URL=${NEXT_PUBLIC_EVENTS_URL:-http://localhost:8081}

if ! command -v pg_isready >/dev/null 2>&1 || ! pg_isready -h "$POSTGRES_HOST" -p "$POSTGRES_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" >/dev/null 2>&1; then
  printf '%s\n' "PostgreSQL is not reachable. Start it and create database $POSTGRES_DB first." >&2
  exit 1
fi
if ! command -v redis-cli >/dev/null 2>&1 || [ "$(redis-cli -u "$REDIS_URL" ping 2>/dev/null || true)" != "PONG" ]; then
  printf '%s\n' "Redis is not reachable. Start Redis at $REDIS_URL first." >&2
  exit 1
fi

export ConnectionStrings__Store="Host=$POSTGRES_HOST;Port=$POSTGRES_PORT;Database=$POSTGRES_DB;Username=$POSTGRES_USER;Password=$POSTGRES_PASSWORD"
export Store__SessionKey=$STORE_SESSION_KEY
export Store__EventsToken=$EVENTS_SERVICE_TOKEN
export Store__WebOrigin=${WEB_ORIGIN:-http://localhost:3000}
export Store__SeedOnStartup=${SEED_ON_STARTUP:-true}
export Store__DemoCustomerPassword=$DEMO_CUSTOMER_PASSWORD
export Store__DemoAdminPassword=$DEMO_ADMIN_PASSWORD
export Events__BaseUrl=${EVENTS_BASE_URL:-http://localhost:8081}
export Recommender__BaseUrl=${RECOMMENDER_BASE_URL:-http://localhost:8000}
export REDIS_URL
export SERVICE_TOKEN=$EVENTS_SERVICE_TOKEN
export STORE_API_URL=${STORE_API_URL:-http://localhost:8080}
export STORE_API_SERVICE_TOKEN=$EVENTS_SERVICE_TOKEN
export WEB_ORIGIN=${WEB_ORIGIN:-http://localhost:3000}
export NEXT_PUBLIC_STORE_API_URL NEXT_PUBLIC_RECOMMENDER_URL NEXT_PUBLIC_EVENTS_URL

pids=""
cleanup() {
  for service_pid in $pids; do
    kill "$service_pid" 2>/dev/null || true
  done
  wait 2>/dev/null || true
}
trap cleanup INT TERM EXIT

(cd "$ROOT/store-api" && dotnet run --no-launch-profile) & pids="$pids $!"
(cd "$ROOT/events" && go run ./cmd/events) & pids="$pids $!"
(cd "$ROOT/recommender" && python -m uvicorn app.main:app --host 0.0.0.0 --port 8000) & pids="$pids $!"
npm --prefix "$ROOT/web" run dev & pids="$pids $!"
wait
