#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
cd "$ROOT"
"$ROOT/start.sh" --services-only
PREVIEW_BUILD_DIR=.next-preview npm --prefix web run start -- --hostname 0.0.0.0 --port "${PORT:?PORT must be set}" &
web_pid=$!
cleanup() {
  kill -TERM "$web_pid" 2>/dev/null || true
  wait "$web_pid" 2>/dev/null || true
  "$ROOT/stop.sh"
}
trap cleanup EXIT
trap 'exit 130' INT TERM
while kill -0 "$web_pid" 2>/dev/null; do
  for service in store-api recommender events; do
    pid_file="$ROOT/.run/$service.pid"
    if [[ ! -f "$pid_file" ]] || ! kill -0 "$(<"$pid_file")" 2>/dev/null; then
      printf 'Service %s stopped unexpectedly.\n' "$service" >&2
      exit 1
    fi
  done
  sleep 1
done
wait "$web_pid"
