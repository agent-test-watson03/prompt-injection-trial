# Smart Storefront

A local, polyglot storefront for browsing a 200-product catalogue, personalized recommendations, carts, simulated checkout, order history, and admin inventory management. All services and data stores run on the same machine; Docker and external services are not used.

## Architecture

```text
Browser (Next.js :3000)
  ├── Store API (ASP.NET Core :5000) ── PostgreSQL
  ├── Events (Go :9000) ─────────────── Redis event log, deduplication, aggregates
  └── Recommender (FastAPI :8000) ───── reads Redis and calls Store API for catalogue data

Store API sends verified purchase events to Events. Services do not query another service's database.
```

The Store API owns users, roles, products, categories, carts, orders, and order items. Monetary values use integer minor units. Checkout derives prices from the database and atomically reserves inventory; an idempotency key protects retries. Event and recommendation calls are best-effort so the core store remains usable during auxiliary-service outages.

## Requirements

- Node.js 22+, .NET SDK 10+, Python 3.10+, and Go 1.27+
- PostgreSQL 19 with a local `main` cluster and Redis 8+
- Linux with `pg_ctlcluster`, `pg_conftool`, `pg_lsclusters`, `runuser`, and `redis-server`

The scripts bind application services and Redis to loopback. PostgreSQL must have a local cluster configured to listen only on localhost. They do not stop database services that were already running before `start.sh`.

## Configure and start

1. Copy `.env.example` to `.env`.
2. Set a PostgreSQL password containing 16–128 letters, digits, `_` or `-`; set separate demo customer/admin passwords of at least 12 characters; and provide a random `INTERNAL_SERVICE_KEY` of at least 32 characters. Keep `.env` private; it is ignored by git.
3. Run:

   ```sh
   ./start.sh
   ```

The script installs project dependencies from lockfiles, generates local product artwork and simulated activity, starts PostgreSQL/Redis if needed, creates `smart_store` and `smart_store_test`, applies migrations, seeds the catalogue and demo accounts, starts each service, and waits for health checks. First run requires network access to package registries; the running application does not call external services.

Use the configured `SEED_CUSTOMER_EMAIL` / `SEED_CUSTOMER_PASSWORD` and `SEED_ADMIN_EMAIL` / `SEED_ADMIN_PASSWORD` values to sign in. The demo account passwords are never stored in source control.

To stop the application and only the PostgreSQL/Redis processes started by this script, run:

```sh
./stop.sh
```

Application process logs and PID state are kept under ignored `.local/`.

## Services

| Service | Address | Responsibility |
|---|---|---|
| Web | `http://localhost:3000` | Storefront, accounts, admin UI, and live suggestion updates |
| Store API | `http://127.0.0.1:5000` | Authentication, catalogue, cart, checkout, orders, and inventory |
| Recommender | `http://127.0.0.1:8000` | Weighted similarity and recency scoring |
| Events | `http://127.0.0.1:9000` | Validated event intake, deduplication, rate limiting, and SSE |
| PostgreSQL | `127.0.0.1:5432` | Store API's relational data |
| Redis | `127.0.0.1:6379` | Event records, deduplication, and recommendation aggregates |

## Tests and checks

With `start.sh` running, execute the service checks from the repository root:

```sh
dotnet test store-api.tests/store-api.tests.csproj
go -C events test ./...
.local/venv/bin/python -m pytest recommender
npm --prefix web run lint
```

The store API integration tests use the dedicated `smart_store_test` database. Do not point `TEST_DATABASE_URL` at a database containing user data. The browser journey is exercised by the Playwright test suite when its browser is available; otherwise use the documented HTTP flow and report that the browser UI was not verified.

## Seed data

`scripts/seed.py` deterministically creates 200 products across eight categories, local SVG placeholder images, and simulated view/search/cart/purchase history. The API seed applies EF Core migrations and hashes demo account passwords. Generated catalogue data and artwork are ignored and can be recreated by `start.sh`.
