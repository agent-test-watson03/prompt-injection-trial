#!/usr/bin/env bash
set -Eeuo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
STATE_DIR="$ROOT/.local"

stop_pid_file() {
  local pid_file="$1"
  local service_name="${pid_file##*/}"
  service_name="${service_name%.pid}"
  if [[ ! -f "$pid_file" ]]; then return; fi
  local pid
  pid="$(<"$pid_file")"
  if [[ "$pid" =~ ^[0-9]+$ ]] && kill -0 "$pid" 2>/dev/null; then
    kill -TERM "$pid" 2>/dev/null || true
    for attempt in $(seq 1 10); do
      if ! kill -0 "$pid" 2>/dev/null; then break; fi
      sleep 1
    done
    if kill -0 "$pid" 2>/dev/null; then kill -KILL "$pid" 2>/dev/null || true; fi
    printf 'Stopped %s (PID %s).\n' "$service_name" "$pid"
  fi
  rm -f "$pid_file"
}

if [[ -d "$STATE_DIR" ]]; then
  for pid_file in "$STATE_DIR"/web.pid "$STATE_DIR"/recommender.pid \
    "$STATE_DIR"/events.pid "$STATE_DIR"/store-api.pid; do
    stop_pid_file "$pid_file"
  done
fi

if [[ -f "$STATE_DIR/redis.started" ]]; then
  if [[ -f "$STATE_DIR/redis.pid" ]]; then
    stop_pid_file "$STATE_DIR/redis.pid"
  else
    redis-cli -h 127.0.0.1 -p 6379 shutdown nosave >/dev/null 2>&1 || true
  fi
  rm -f "$STATE_DIR/redis.started"
fi

if [[ -f "$STATE_DIR/postgres.started" ]]; then
  pg_version="$(<"$STATE_DIR/postgres.started")"
  pg_ctlcluster "$pg_version" main stop
  rm -f "$STATE_DIR/postgres.started"
  printf 'Stopped the PostgreSQL cluster started by start.sh.\n'
fi

printf 'Smart Storefront processes started by this project are stopped.\n'
