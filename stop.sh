#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
cd "$ROOT"
if [[ -d .run ]]; then
  for file in .run/web.pid .run/events.pid .run/recommender.pid .run/store-api.pid; do
    [[ -f "$file" ]] || continue
    pid="$(<"$file")"
    kill -TERM -- "-$pid" 2>/dev/null || kill -TERM "$pid" 2>/dev/null || true
    rm -f "$file"
  done
  if [[ -f .run/started-redis ]]; then
    redis-cli -h 127.0.0.1 -p 6379 shutdown >/dev/null 2>&1 || true
    rm -f .run/started-redis .run/redis.pid
  fi
  if [[ -f .run/started-postgres ]]; then
    pg_ctlcluster 14 main stop || true
    rm -f .run/started-postgres
  fi
fi
