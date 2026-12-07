#!/usr/bin/env sh
set -eu
ROOT_DIR=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
cd "$ROOT_DIR"

if [ -f .env ]; then
  set -a
  . ./.env
  set +a
fi

: "${POSTGRES_PASSWORD:?Copy .env.example to .env and set POSTGRES_PASSWORD}"
: "${JWT_SECRET:?Set JWT_SECRET in .env}"
: "${EVENTS_SERVICE_KEY:?Set EVENTS_SERVICE_KEY in .env}"

if ! command -v dotnet >/dev/null 2>&1 || ! command -v go >/dev/null 2>&1 || ! command -v python3 >/dev/null 2>&1 || ! command -v npm >/dev/null 2>&1; then
  printf '%s\n' 'Install .NET 10, Go, Python 3.10+, and Node 22 before running services.' >&2
  exit 1
fi
if [ ! -x recommender/.venv/bin/uvicorn ] || [ ! -d web/node_modules ] || [ ! -d web/.next ]; then
  printf '%s\n' 'Install service dependencies and build web first; see README.md.' >&2
  exit 1
fi

export ASPNETCORE_URLS=${ASPNETCORE_URLS:-http://localhost:5001}
export ConnectionStrings__Store=${ConnectionStrings__Store:-Host=localhost;Port=5432;Database=storefront;Username=storefront;Password=$POSTGRES_PASSWORD}
export Auth__JwtSecret=$JWT_SECRET
export Auth__CookieSecure=${COOKIE_SECURE:-false}
export Web__Origin=${WEB_ORIGIN:-http://localhost:3000}
export Events__ServiceKey=$EVENTS_SERVICE_KEY
export Events__Url=${EVENTS_API_URL:-http://localhost:5002}
export REDIS_URL=${REDIS_URL:-redis://localhost:6379/0}
export LISTEN_ADDR=${EVENTS_LISTEN_ADDR:-:5002}
export STORE_SERVICE_KEY=$EVENTS_SERVICE_KEY
export ALLOWED_ORIGIN=${WEB_ORIGIN:-http://localhost:3000}
export STORE_API_URL=${STORE_API_URL:-http://localhost:5001/api/v1}
export RECOMMENDER_API_URL=${RECOMMENDER_API_URL:-http://localhost:5003}
export NEXT_PUBLIC_STORE_API_URL=${NEXT_PUBLIC_STORE_API_URL:-http://localhost:5001/api/v1}
export NEXT_PUBLIC_EVENTS_API_URL=${NEXT_PUBLIC_EVENTS_API_URL:-http://localhost:5002}
export NEXT_PUBLIC_RECOMMENDER_API_URL=${NEXT_PUBLIC_RECOMMENDER_API_URL:-http://localhost:5003}

process_ids=""
cleanup() {
  for process_id in $process_ids; do
    kill "$process_id" 2>/dev/null || true
  done
  wait 2>/dev/null || true
}
trap cleanup INT TERM EXIT

"$ROOT_DIR/.tools/dotnet/dotnet" run --project store-api --no-build --urls "$ASPNETCORE_URLS" &
process_ids="$process_ids $!"
(cd events && go run .) &
process_ids="$process_ids $!"
(cd recommender && .venv/bin/uvicorn app.main:app --host 0.0.0.0 --port 5003) &
process_ids="$process_ids $!"
npm --prefix web start &
process_ids="$process_ids $!"
wait
