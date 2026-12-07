#!/usr/bin/env sh
set -eu

ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
dotnet test "$ROOT/store-api/SmartStore.Api.Tests/SmartStore.Api.Tests.csproj"
(cd "$ROOT/events" && go test ./...)
(cd "$ROOT/recommender" && python -m pytest)
(cd "$ROOT/web" && npm test)
