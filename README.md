# Smart Storefront

A responsive e-commerce storefront backed by separate commerce, event, and recommendation services. PostgreSQL is owned only by `store-api`; Redis is used by the event and recommendation services. Optional recommendation/event failures do not take down the core store.

## Architecture

```text
                         ┌─────────────────┐
 Browser ───────────────▶│ web             │ Next.js / TypeScript
   │                     │ storefront + SSE│
   │                     └───────┬─────────┘
   │                             │ REST / EventSource
   │             ┌───────────────┼────────────────┐
   ▼             ▼               ▼                ▼
┌──────────┐ ┌──────────────┐ ┌────────────┐ ┌──────────────┐
│ store-api│ │ events       │ │ recommender│ │ contracts    │
│ ASP.NET  │ │ Go           │ │ FastAPI    │ │ OpenAPI/JSON │
└────┬─────┘ └─────┬────────┘ └─────┬──────┘ └──────────────┘
     │             └──────────┬─────┘
┌────▼─────┐             ┌────▼─────┐
│PostgreSQL│             │ Redis    │
│commerce  │             │events +  │
│only      │             │signals   │
└──────────┘             └──────────┘
```

The browser never sends purchase events. `store-api` emits purchase signals after a successful transactional checkout. Product, cart and order reads/writes go through `store-api`; no service connects to another service's database.

## Requirements

- Docker Compose plugin for the one-command stack, or local .NET 10 SDK, Go 1.27+, Python 3.12+, Node.js 22+, PostgreSQL 17+, and Redis 7+ for direct execution.
- Create `.env` from `.env.example`; set strong, distinct values for `POSTGRES_PASSWORD`, `STORE_SESSION_KEY`, `EVENTS_SERVICE_TOKEN`, `DEMO_CUSTOMER_PASSWORD`, and `DEMO_ADMIN_PASSWORD`. Demo passwords must be at least 12 characters. Never commit `.env`.

## Start the full stack with Docker

```sh
cp .env.example .env
# Edit .env and set all required secrets and demo passwords.
docker compose up --build
```

Open `http://localhost:3000`. The Store API health check is at `http://localhost:8080/health`; API documentation is available at `http://localhost:8080/swagger` in development. Compose starts PostgreSQL, Redis, the API, event intake, recommender and web app.

To stop the local stack, use `Ctrl+C`, then `docker compose down`. Persistent PostgreSQL data lives in the `postgres-data` volume; `docker compose down -v` deletes that local data.

## Run without Docker

Install and start PostgreSQL and Redis locally, create a database matching `.env`, install the service dependencies, then run:

```sh
(cd web && npm ci)
(cd recommender && python -m venv .venv && .venv/bin/pip install -r requirements.txt)
(cd events && go mod download)
```

```sh
cp .env.example .env
# Edit .env with local connection/secrets/password values.
./scripts/run-local.sh
```

The script checks that PostgreSQL and Redis are reachable and starts the web and three application services directly with their native runtimes. It leaves database lifecycle to the local machine. Press `Ctrl+C` to stop the launched application processes.

## Seed data

The API applies EF Core migrations at startup. Seed 200 distinct products in 8 categories, demo customer/admin accounts and simulated shopping history through the explicit seed command:

```sh
cd store-api && dotnet run -- --seed
```

The two demo account passwords are read from `DEMO_CUSTOMER_PASSWORD` and `DEMO_ADMIN_PASSWORD`. The seed command is safe to rerun.

## Tests

```sh
./scripts/test-all.sh
```

This runs the store API unit/integration suite, Go service tests, FastAPI tests, and web unit tests. The browser journey is kept separate so environments without a Playwright browser can still run service tests:

```sh
cd web && npx playwright test
```

The browser test covers browse, recommendations changing after an action, cart, simulated payment, and order history. The backend tests exercise validation, duplicate event delivery, dependency outages, last-stock concurrent checkout, idempotency and cross-user order access.

## Service boundaries

| Service | Owns | Calls |
|---|---|---|
| `web` | Pages, client interactions, guest session identifier | Store API, event intake, recommender SSE |
| `store-api` | Users, roles, products, categories, carts, orders, inventory, migrations | PostgreSQL; trusted event publish and recommendation requests |
| `events` | Event validation, rate limits, deduplication and aggregates | Redis; trusted purchase requests from store-api only |
| `recommender` | Weighted ranking and SSE stream | Redis event aggregates and Store API catalog data over HTTP |
| `contracts` | HTTP schemas and payload contracts | Shared by service tests and clients |

Money is stored as integer minor units (USD cents). Order items snapshot the catalog price at purchase. Checkout uses a database transaction, row-level stock protection, and an idempotency key. Payment is deliberately simulated and never contacts a payment provider.

## Design direction

For everyday shoppers, the interface is bright, clear and responsive, with an emerald commerce palette, warm orange accents, readable Nunito typography and compact product-first layouts. The distinguishing touch is the green purchase action paired with clean, scannable product imagery.