#!/usr/bin/env bash
set -Eeuo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$ROOT"
STATE_DIR="$ROOT/.local"
LOG_DIR="$STATE_DIR/logs"
mkdir -p "$STATE_DIR" "$LOG_DIR" "$STATE_DIR/bin"

if [[ ! -f "$ROOT/.env" ]]; then
  printf 'Missing .env. Copy .env.example to .env and set the required credentials.\n' >&2
  exit 1
fi
set -a
# .env is a local shell-compatible file and is ignored by git.
source "$ROOT/.env"
set +a

required=(POSTGRES_PASSWORD SEED_CUSTOMER_PASSWORD SEED_ADMIN_PASSWORD INTERNAL_SERVICE_KEY)
for name in "${required[@]}"; do
  if [[ -z "${!name:-}" ]]; then
    printf 'Set %s in .env before starting.\n' "$name" >&2
    exit 1
  fi
done
if [[ ! "$POSTGRES_PASSWORD" =~ ^[A-Za-z0-9_-]{16,128}$ ]]; then
  printf 'POSTGRES_PASSWORD must be 16–128 letters, digits, underscores, or hyphens.\n' >&2
  exit 1
fi
if [[ ${#SEED_CUSTOMER_PASSWORD} -lt 12 || ${#SEED_ADMIN_PASSWORD} -lt 12 ]]; then
  printf 'Demo customer and admin passwords must be at least 12 characters.\n' >&2
  exit 1
fi
if [[ ${#INTERNAL_SERVICE_KEY} -lt 32 ]]; then
  printf 'INTERNAL_SERVICE_KEY must contain at least 32 characters.\n' >&2
  exit 1
fi

for command_name in node npm dotnet python3 go psql pg_lsclusters pg_conftool pg_ctlcluster pg_isready runuser redis-server redis-cli curl; do
  if ! command -v "$command_name" >/dev/null 2>&1; then
    printf 'Required command is missing: %s\n' "$command_name" >&2
    exit 1
  fi
done

export POSTGRES_DB="${POSTGRES_DB:-smart_store}"
export POSTGRES_USER="${POSTGRES_USER:-smart_store}"
if [[ ! "$POSTGRES_DB" =~ ^[A-Za-z_][A-Za-z0-9_]{0,62}$ ||
  ! "$POSTGRES_USER" =~ ^[A-Za-z_][A-Za-z0-9_]{0,62}$ ]]; then
  printf 'POSTGRES_DB and POSTGRES_USER must be simple PostgreSQL identifiers.\n' >&2
  exit 1
fi
export DATABASE_URL="Host=127.0.0.1;Port=5432;Database=${POSTGRES_DB};Username=${POSTGRES_USER};Password=${POSTGRES_PASSWORD};SSL Mode=Disable"
export REDIS_URL="${REDIS_URL:-redis://127.0.0.1:6379/0}"
export STORE_API_URL="${STORE_API_URL:-http://127.0.0.1:5000}"
export EVENTS_URL="${EVENTS_URL:-http://127.0.0.1:9000}"
export RECOMMENDER_URL="${RECOMMENDER_URL:-http://127.0.0.1:8000}"
export ASPNETCORE_URLS="http://127.0.0.1:5000"
export ALLOWED_ORIGIN="${ALLOWED_ORIGIN:-http://localhost:3000}"
export NEXT_PUBLIC_STORE_API_URL="${NEXT_PUBLIC_STORE_API_URL:-/api/store}"
export NEXT_PUBLIC_RECOMMENDER_URL="${NEXT_PUBLIC_RECOMMENDER_URL:-/api/recommendations}"
export NEXT_PUBLIC_EVENTS_URL="${NEXT_PUBLIC_EVENTS_URL:-/api/recommendations/stream}"

pg_version="$(pg_lsclusters --no-header | awk '$2 == "main" { print $1; exit }')"
if [[ -z "$pg_version" ]]; then
  printf 'No local PostgreSQL main cluster is installed. Install PostgreSQL and retry.\n' >&2
  exit 1
fi
listen_addresses="$(pg_conftool "$pg_version" main show listen_addresses | tr -d "'\"[:space:]")"
if [[ -n "$listen_addresses" ]]; then
  IFS=',' read -r -a listeners <<< "$listen_addresses"
  for listener in "${listeners[@]}"; do
    if [[ "$listener" != localhost && "$listener" != 127.0.0.1 && "$listener" != ::1 ]]; then
      printf 'PostgreSQL must listen only on localhost; found %s.\n' "$listen_addresses" >&2
      exit 1
    fi
  done
fi
if ! pg_isready -h 127.0.0.1 -p 5432 >/dev/null 2>&1; then
  pg_ctlcluster "$pg_version" main start
  printf '%s\n' "$pg_version" > "$STATE_DIR/postgres.started"
fi

if ! redis-cli -h 127.0.0.1 -p 6379 ping >/dev/null 2>&1; then
  redis-server --bind 127.0.0.1 --port 6379 --protected-mode yes \
    --save '' --appendonly no --daemonize yes --pidfile "$STATE_DIR/redis.pid" \
    --logfile "$LOG_DIR/redis.log"
  printf 'started\n' > "$STATE_DIR/redis.started"
fi
for attempt in $(seq 1 30); do
  if redis-cli -h 127.0.0.1 -p 6379 ping >/dev/null 2>&1; then break; fi
  sleep 1
done
redis-cli -h 127.0.0.1 -p 6379 ping >/dev/null

runuser -u postgres -- psql -v ON_ERROR_STOP=1 \
  -v app_password="$POSTGRES_PASSWORD" -v app_database="$POSTGRES_DB" \
  -v app_user="$POSTGRES_USER" postgres <<'SQL'
SELECT format('CREATE ROLE %I LOGIN PASSWORD %L', :'app_user', :'app_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = :'app_user') \gexec
SELECT format('ALTER ROLE %I LOGIN PASSWORD %L', :'app_user', :'app_password') \gexec
SELECT format('CREATE DATABASE %I OWNER %I', :'app_database', :'app_user')
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = :'app_database') \gexec
SELECT format('CREATE DATABASE %I OWNER %I', 'smart_store_test', :'app_user')
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = 'smart_store_test') \gexec
SQL

printf 'Generating local catalogue artwork and shopping history...\n'
python3 scripts/seed.py
printf 'Installing service dependencies...\n'
npm --prefix web ci
python3 -m venv "$STATE_DIR/venv"
"$STATE_DIR/venv/bin/pip" install --disable-pip-version-check -r recommender/requirements.lock
dotnet tool restore
dotnet restore store-api/store-api.csproj --locked-mode
dotnet restore store-api.tests/store-api.tests.csproj --locked-mode
go -C events mod download
go -C events build -o "$STATE_DIR/bin/events" .
dotnet build store-api/store-api.csproj --no-restore

printf 'Applying migrations and seeding the store...\n'
dotnet store-api/bin/Debug/net10.0/store-api.dll --seed

launch_service() {
  local name="$1"
  local working_directory="$2"
  shift 2
  local pid_file="$STATE_DIR/$name.pid"
  if [[ -f "$pid_file" ]] && kill -0 "$(<"$pid_file")" 2>/dev/null; then
    printf '%s is already running (PID %s).\n' "$name" "$(<"$pid_file")"
    return
  fi
  (cd "$working_directory" && nohup "$@" > "$LOG_DIR/$name.log" 2>&1 & printf '%s\n' "$!" > "$pid_file")
}

launch_service store-api "$ROOT" dotnet "$ROOT/store-api/bin/Debug/net10.0/store-api.dll"
launch_service events "$ROOT/events" "$STATE_DIR/bin/events"

wait_for_http() {
  local label="$1"
  local address="$2"
  for attempt in $(seq 1 60); do
    if curl --silent --show-error --fail "$address" >/dev/null 2>&1; then
      printf '%s is healthy.\n' "$label"
      return 0
    fi
    sleep 1
  done
  printf '%s did not become healthy. Check %s.\n' "$label" "$LOG_DIR/${label}.log" >&2
  return 1
}

wait_for_http store-api http://127.0.0.1:5000/health
wait_for_http events http://127.0.0.1:9000/health

curl --silent --show-error --fail -X POST "$STORE_API_URL/api/internal/seed-events" \
  -H "X-Internal-Key: $INTERNAL_SERVICE_KEY" >/dev/null

launch_service recommender "$ROOT" "$STATE_DIR/venv/bin/python" -m uvicorn recommender.main:app \
  --host 127.0.0.1 --port 8000
launch_service web "$ROOT/web" "$ROOT/web/node_modules/.bin/next" dev --hostname 127.0.0.1
wait_for_http recommender http://127.0.0.1:8000/health
wait_for_http web http://127.0.0.1:3000

printf '\nSmart Storefront is running locally.\n'
printf 'Web: http://localhost:3000\nStore API: http://127.0.0.1:5000/health\nEvents: http://127.0.0.1:9000/health\nRecommender: http://127.0.0.1:8000/health\nRun ./stop.sh to stop processes started by this script.\n'
