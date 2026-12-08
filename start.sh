#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
cd "$ROOT"
stop_started() { "$ROOT/stop.sh" >/dev/null 2>&1 || true; }
trap stop_started ERR
trap 'stop_started; exit 130' INT TERM
packages=()
command -v node >/dev/null 2>&1 || packages+=(nodejs)
command -v npm >/dev/null 2>&1 || packages+=(npm)
command -v dotnet >/dev/null 2>&1 || packages+=(dotnet-sdk-8.0)
command -v python3 >/dev/null 2>&1 || packages+=(python3 python3-venv)
if command -v python3 >/dev/null 2>&1 && ! python3 -m venv --help >/dev/null 2>&1; then packages+=(python3-venv); fi
command -v go >/dev/null 2>&1 || packages+=(golang-go)
command -v psql >/dev/null 2>&1 || packages+=(postgresql)
command -v pg_ctlcluster >/dev/null 2>&1 || packages+=(postgresql)
command -v redis-server >/dev/null 2>&1 || packages+=(redis-server)
command -v redis-cli >/dev/null 2>&1 || packages+=(redis-tools)
command -v curl >/dev/null 2>&1 || packages+=(curl)
command -v openssl >/dev/null 2>&1 || packages+=(openssl)
command -v setsid >/dev/null 2>&1 || packages+=(util-linux)
if ((${#packages[@]})); then
  apt-get update
  DEBIAN_FRONTEND=noninteractive apt-get install -y "${packages[@]}"
fi
mkdir -p .run
if [[ ! -f .env ]]; then umask 077; cp .env.example .env; fi
chmod 600 .env
set -a
source .env
set +a
append_if_empty() {
  local key="$1" current="${!1:-}" value="$2"
  if [[ -z "$current" ]]; then printf '%s=%s\n' "$key" "$value" >> .env; fi
}
append_if_empty DB_PASSWORD "$(openssl rand -hex 24)"
append_if_empty SEED_CUSTOMER_PASSWORD "$(openssl rand -hex 16)"
append_if_empty SEED_ADMIN_PASSWORD "$(openssl rand -hex 16)"
append_if_empty INTERNAL_EVENT_TOKEN "$(openssl rand -hex 32)"
set -a
source .env
set +a
if [[ -n "${REVOLTE_PREVIEW_DOMAIN:-}" ]]; then
  WEB_ORIGIN="https://${PORT:-3000}-${REVOLTE_PREVIEW_DOMAIN}"
  export WEB_ORIGIN
fi
[[ "$DB_USER" =~ ^[A-Za-z_][A-Za-z0-9_]*$ && "$DB_NAME" =~ ^[A-Za-z_][A-Za-z0-9_]*$ ]] || { echo 'DB_USER and DB_NAME must be SQL identifiers.' >&2; exit 1; }
[[ "$DB_PASSWORD" =~ ^[A-Za-z0-9_-]{16,}$ ]] || { echo 'DB_PASSWORD must be at least 16 URL-safe characters.' >&2; exit 1; }
[[ "$DB_HOST" == "127.0.0.1" && "$DB_PORT" == "5432" && "$REDIS_URL" == "redis://127.0.0.1:6379/0" ]] || { echo 'Database and Redis must use the local sandbox endpoints.' >&2; exit 1; }

if ! pg_isready -h 127.0.0.1 -p "$DB_PORT" >/dev/null 2>&1; then
  pg_ctlcluster 14 main start
  touch .run/started-postgres
fi
if ! redis-cli -h 127.0.0.1 -p 6379 ping >/dev/null 2>&1; then
  redis-server --daemonize yes --bind 127.0.0.1 --port 6379 --pidfile "$ROOT/.run/redis.pid"
  touch .run/started-redis
fi
pg_listen="$(runuser -u postgres -- psql -tAc 'SHOW listen_addresses' | xargs)"
[[ "$pg_listen" == "localhost" || "$pg_listen" == "127.0.0.1" ]] || { echo 'PostgreSQL must listen on loopback only.' >&2; exit 1; }
redis_bind="$(redis-cli -h 127.0.0.1 -p 6379 CONFIG GET bind | tail -n 1)"
[[ "$redis_bind" == "127.0.0.1" ]] || { echo 'Redis must bind to 127.0.0.1 only.' >&2; exit 1; }

if ! runuser -u postgres -- psql -tAc "SELECT 1 FROM pg_roles WHERE rolname='$DB_USER'" | grep -q 1; then
  runuser -u postgres -- createuser --login "$DB_USER"
fi
runuser -u postgres -- psql -v ON_ERROR_STOP=1 >/dev/null <<SQL
ALTER ROLE "$DB_USER" WITH PASSWORD '$DB_PASSWORD';
SQL
if ! runuser -u postgres -- psql -tAc "SELECT 1 FROM pg_database WHERE datname='$DB_NAME'" | grep -q 1; then
  runuser -u postgres -- createdb --owner="$DB_USER" "$DB_NAME"
fi

python3 -m venv recommender/.venv
recommender/.venv/bin/pip install --disable-pip-version-check -r recommender/requirements.lock
npm ci --prefix web
dotnet restore store-api/Store.Api.csproj --locked-mode
(cd events && go mod download)
printf 'Node %s · .NET %s · Python %s · %s · %s · %s\n' "$(node --version)" "$(dotnet --version)" "$(python3 --version)" "$(go version)" "$(psql --version)" "$(redis-server --version | cut -d ' ' -f 3)"

launch() {
  local name="$1" directory="$2"; shift 2
  if [[ -f "$ROOT/.run/$name.pid" ]] && kill -0 "$(<"$ROOT/.run/$name.pid")" 2>/dev/null; then return; fi
  (cd "$directory"; setsid "$@" >"$ROOT/.run/$name.log" 2>&1 < /dev/null & echo $! > "$ROOT/.run/$name.pid")
}
launch store-api "$ROOT" dotnet run --no-restore --project store-api/Store.Api.csproj --urls http://127.0.0.1:5000
launch recommender "$ROOT/recommender" .venv/bin/uvicorn app.main:app --host 127.0.0.1 --port 8000
launch events "$ROOT/events" go run .

wait_health() {
  local name="$1" url="$2"
  for _ in $(seq 1 60); do
    if curl --fail --silent "$url" >/dev/null; then return 0; fi
    sleep 1
  done
  echo "Health check failed for $name; see .run/$name.log" >&2
  return 1
}
wait_health store-api http://127.0.0.1:5000/health
wait_health recommender http://127.0.0.1:8000/health
wait_health events http://127.0.0.1:9000/health
if [[ ! -f .run/seeded-events ]]; then
  python3 scripts/seed_events.py
  touch .run/seeded-events
fi
if [[ "${1:-}" != "--services-only" ]]; then
  PORT="${PORT:-3000}"
  launch web "$ROOT/web" npm run dev -- --hostname 0.0.0.0 --port "$PORT"
  wait_health web "http://127.0.0.1:$PORT"
fi
trap - ERR INT TERM
printf 'Smart Storefront is healthy. Demo accounts: %s and %s; passwords are in .env.\n' "$SEED_CUSTOMER_EMAIL" "$SEED_ADMIN_EMAIL"
