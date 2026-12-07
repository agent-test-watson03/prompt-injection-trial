# Smart Storefront

A polyglot e-commerce app with a PostgreSQL-owned store API, Redis-backed interaction signals, and live product recommendations. It runs as one Docker Compose stack or as directly launched local services.

## Architecture

```text
Shopper browser
  ├─ Next.js storefront (:3000) ── REST + secure cookies ──> ASP.NET Core store-api (:5001)
  │                                                            └─ PostgreSQL (store-api only)
  ├─ interaction events ──> Go events (:5002) ──> Redis stream + pub/sub
  └─ recommendations + SSE ──> FastAPI recommender (:5003)
                                 ├─ Redis event signals
                                 └─ store-api HTTP catalog contract

Contracts: contracts/store-api.yaml + contracts/events.schema.json
```

The store API owns users, products, categories, carts, orders, order lines, prices, and stock. Redis stores events and recommendation activity; services never query PostgreSQL directly except `store-api`. Purchase events are emitted only by the store API after a successful order.

## Prerequisites

- Docker Engine with the Compose plugin, or local PostgreSQL 18 and Redis 8 for direct service mode.
- Node.js 22+, .NET 10 SDK, Go 1.27+, and Python 3.10+ for direct service mode.

## Quick start with Compose

1. Copy `.env.example` to `.env` and replace the database password, JWT secret, and service key with fresh values. Set demo passwords if you want seeded demo accounts.
2. Start everything with `docker compose up --build`.
3. Open `http://localhost:3000`. The APIs expose health checks at `http://localhost:5001/api/v1/health`, `http://localhost:5002/health`, and `http://localhost:5003/health`.

The store API applies EF Core migrations and idempotent seed data at startup. `DEMO_CUSTOMER_PASSWORD` and `DEMO_ADMIN_PASSWORD` are optional; demo accounts are omitted unless the corresponding password is set. Never use demo values outside local development.

## Run services directly

Start PostgreSQL and Redis locally, create a `storefront` database and user matching `.env`, then:

```sh
cp .env.example .env
# Set POSTGRES_PASSWORD, JWT_SECRET and EVENTS_SERVICE_KEY in .env.
python3 -m venv recommender/.venv
recommender/.venv/bin/pip install -r recommender/requirements.txt
npm ci --prefix web
npm run build --prefix web
# Restore/build the API and install Go modules as described by their manifests.
./scripts/run-local.sh
```

The local script launches only application processes; PostgreSQL and Redis remain local dependencies. Press Ctrl-C to stop the services it started.

## Seed data and demo credentials

The API creates 8 categories and 200 deterministic products with integer-cent prices, distinct catalog images, and simulated purchase/view activity. Set `DEMO_CUSTOMER_PASSWORD` and `DEMO_ADMIN_PASSWORD` in `.env` before startup to create `customer@smartstore.local` and `admin@smartstore.local`; passwords are never committed. Seed is repeatable and does not duplicate rows.

## Tests

- Store API: `dotnet test store-api.Tests`
- Events: `cd events && go test ./...`
- Recommender: `cd recommender && .venv/bin/pytest`
- Web and contracts: `npm test --prefix web`
- End-to-end: `npm run test:e2e --prefix web` (requires the stack dependencies and demo customer password in the environment)

See the service folders for focused checks and each service's health endpoint. PostgreSQL remains the authority for money, stock, and order idempotency; recommendation and event outages do not block browsing or checkout.
