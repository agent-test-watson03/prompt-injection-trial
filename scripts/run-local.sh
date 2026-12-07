#!/usr/bin/env sh
set -eu

ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
if [ ! -f "$ROOT/.env" ]; then
  printf '%s\n' 'Missing .env. Copy .env.example to .env and set local secrets.' >&2
  exit 1
fi
set -a
. "$ROOT/.env"
set +a

: "${POSTGRES_DB:?Set POSTGRES_DB in .env}"
: "${POSTGRES_USER:?Set POSTGRES_USER in .env}"
: "${POSTGRES_PASSWORD:?Set POSTGRES_PASSWORD in .env}"
: "${STORE_SESSION_KEY:?Set STORE_SESSION_KEY in .env}"
: "${EVENTS_SERVICE_TOKEN:?Set EVENTS_SERVICE_TOKEN in .env}"
: "${DEMO_CUSTOMER_PASSWORD:?Set DEMO_CUSTOMER_PASSWORD in .env}"
: "${DEMO_ADMIN_PASSWORD:?Set DEMO_ADMIN_PASSWORD in .env}"
export ConnectionStrings__Store="Host=${PGHOST:-localhost};Port=${PGPORT:-${POSTGRES_PORT:-5432}};Database=${POSTGRES_DB};Username=${POSTGRES_USER};Password=${POSTGRES_PASSWORD};SSL Mode=Disable"
export Store__SessionKey="$STORE_SESSION_KEY"
export Store__EventsToken="$EVENTS_SERVICE_TOKEN"
export Store__WebOrigin=http://localhost:3000
export Store__DemoCustomerPassword="$DEMO_CUSTOMER_PASSWORD"
export Store__DemoAdminPassword="$DEMO_ADMIN_PASSWORD"
export Store__SeedOnStartup="${SEED_ON_STARTUP:-true}"
export Events__BaseUrl=http://localhost:8081
export SERVICE_TOKEN="$EVENTS_SERVICE_TOKEN"
export STORE_API_URL=http://localhost:8080
export STORE_API_SERVICE_TOKEN="$EVENTS_SERVICE_TOKEN"
export REDIS_URL=redis://localhost:6379/0
export NEXT_PUBLIC_STORE_API_URL=http://localhost:8080
export NEXT_PUBLIC_EVENTS_URL=http://localhost:8081
export NEXT_PUBLIC_RECOMMENDER_URL=http://localhost:8000
export EVENTS_URL=http://localhost:8081
export EVENTS_SERVICE_TOKEN="$EVENTS_SERVICE_TOKEN"

for tool in dotnet go python npm pg_isready redis-cli; do
  if ! command -v "$tool" >/dev/null 2>&1; then
    printf 'Missing required local runtime: %s\n' "$tool" >&2
    exit 1
  fi
done

if ! pg_isready -h "${PGHOST:-localhost}" -p "${PGPORT:-${POSTGRES_PORT:-5432}}" >/dev/null 2>&1; then
  printf '%s\n' 'PostgreSQL is not reachable. Start a local PostgreSQL server first.' >&2
  exit 1
fi
if ! redis-cli -h "${REDIS_HOST:-localhost}" -p "${REDIS_PORT:-6379}" ping >/dev/null 2>&1; then
  printf '%s\n' 'Redis is not reachable. Start a local Redis server first.' >&2
  exit 1
fi

pids=''
stop_services() {
  for process_id in $pids; do
    kill "$process_id" 2>/dev/null || true
  done
  wait 2>/dev/null || true
}
trap stop_services EXIT INT TERM

(cd "$ROOT/store-api" && dotnet run --urls http://localhost:8080) &
pids="$pids $!"
(cd "$ROOT/events" && go run ./cmd/events) &
pids="$pids $!"
(cd "$ROOT/recommender" && python -m uvicorn app.main:app --host 0.0.0.0 --port 8000) &
pids="$pids $!"
(cd "$ROOT/web" && npm run dev) &
pids="$pids $!"

wait
