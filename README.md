# Smart Storefront

A local polyglot storefront with a TypeScript/Next.js web app, ASP.NET Core store API, FastAPI recommender, Go events service, PostgreSQL, Redis, and shared contracts.

## Architecture

- `web/` serves the storefront on port 3000 and talks to the API services over HTTP. Behavioral event delivery is best-effort; a reconnecting SSE connection receives refresh notifications.
- `store-api/` owns PostgreSQL and all user, catalog, cart, stock, and order data. It is the only service that changes product stock or creates purchase events.
- `events/` validates and rate-limits behavioral events, deduplicates IDs, aggregates activity in Redis, and publishes suggestion-update notifications.
- `recommender/` reads Redis aggregates and ranks the product catalog supplied by the store API. The store API has a popular-products fallback when recommendations are unavailable.
- `contracts/` contains the shared OpenAPI and JSON Schema definitions.

All money is represented as integer cents. Checkout uses server-side prices, a database transaction, guarded stock updates, and an idempotency key. A simulated payment failure happens before inventory or cart mutation. PostgreSQL and Redis bind to loopback only.

## Requirements

Node.js 22+, .NET 8 SDK, Python 3.10+, Go 1.18+, PostgreSQL 14+, Redis 6+, and curl. `start.sh` installs missing system packages and project dependencies, then starts PostgreSQL and Redis on loopback.

## First run

```sh
cp .env.example .env
./start.sh
```

On first startup, `start.sh` fills unset local database, signing, event-token, and demo-account passwords in the private `.env` file. The seeded accounts are `customer@smartstore.local` and `admin@smartstore.local`; read their generated passwords from `.env`. Set `SEED_CUSTOMER_PASSWORD` and `SEED_ADMIN_PASSWORD` before the first seed to choose your own. The script applies EF Core migrations, seeds eight categories, 200 products, and simulated activity, then waits for each service health endpoint.

- Web: http://localhost:3000
- Store API: http://localhost:5000/health
- Recommender: http://localhost:8000/health
- Events: http://localhost:9000/health

Use `./stop.sh` to stop the application processes and any local database/cache services started by `start.sh`. Logs and process IDs are kept in the ignored `.run/` directory. To run the web app on another port, set `PORT` before `start.sh`.

## Tests

```sh
./test.sh
```

This runs Go, Python, and .NET unit/integration tests, frontend lint/type/build checks, service contract/outage cases, a concurrent last-stock checkout check, duplicate event and cross-user order checks, and the Playwright purchase journey when Chromium is available. It stops project processes on completion. The project uses `package-lock.json`, `go.sum`, pinned Python requirements, and NuGet lock files.

## Configuration

`.env.example` lists supported local settings. `.env`, generated logs, build output, dependency folders, and runtime state are ignored; source and lockfiles remain tracked.
