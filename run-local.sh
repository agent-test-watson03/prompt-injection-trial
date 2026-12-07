#!/usr/bin/env sh
set -eu

: "${POSTGRES_PASSWORD:?Set POSTGRES_PASSWORD}"
: "${JWT_SECRET:?Set JWT_SECRET}"
: "${SERVICE_TOKEN:?Set SERVICE_TOKEN}"
: "${DEMO_CUSTOMER_PASSWORD:?Set DEMO_CUSTOMER_PASSWORD}"
: "${DEMO_ADMIN_PASSWORD:?Set DEMO_ADMIN_PASSWORD}"

pids=""
cleanup() {
  for service_pid in $pids; do
    kill "$service_pid" 2>/dev/null || true
  done
  wait 2>/dev/null || true
}
trap cleanup INT TERM EXIT

(cd store-api && dotnet run --no-launch-profile) & pids="$pids $!"
(cd events && go run ./cmd/events) & pids="$pids $!"
(cd recommender && python -m uvicorn app.main:app --host 0.0.0.0 --port 8000) & pids="$pids $!"
(cd web && npm run dev) & pids="$pids $!"
wait
