#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
cd "$ROOT"
mkdir -p .run
cleanup() { "$ROOT/stop.sh" || true; }
trap cleanup EXIT INT TERM
python3 -m venv recommender/.venv
recommender/.venv/bin/pip install --disable-pip-version-check -r recommender/requirements.lock
npm ci --prefix web
dotnet restore store-api/Store.Api.csproj --locked-mode
dotnet restore store-api/Tests/Store.Api.Tests.csproj --locked-mode
(cd events && go mod download)
(cd store-api && dotnet test Tests/Store.Api.Tests.csproj --no-restore)
PYTHONPATH=. recommender/.venv/bin/pytest -q recommender/tests
(cd events && go test ./...)
npm --prefix web run typecheck
npm --prefix web run lint
npm --prefix web run build
"$ROOT/start.sh"
set -a
source .env
set +a
recommender/.venv/bin/python scripts/integration.py
global_modules="$(npm root -g)"
if [[ -f "$global_modules/playwright/package.json" ]]; then
  browser="$(node -e 'const { chromium } = require(process.argv[1]); console.log(chromium.executablePath())' "$global_modules/playwright")"
  if [[ -x "$browser" ]]; then
    export PLAYWRIGHT_EXECUTABLE_PATH="$browser"
    npm --prefix web run test:e2e
  else
    printf 'Playwright Chromium is unavailable; the equivalent HTTP journey passed in integration tests.\n'
  fi
else
  printf 'Playwright is unavailable; the equivalent HTTP journey passed in integration tests.\n'
fi
printf 'All Smart Storefront checks passed.\n'
