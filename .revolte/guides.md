# Project conventions

## Design

- Design read: shoppers need calm, quick product discovery and confident checkout; keep the product imagery and recommendations prominent without extra chrome.
- Preset: commerce. Mood: clean. Use the commerce green palette, Inter for heading/body, 8px controls, comfortable density, and subtle borders/elevation.
- Use semantic theme tokens, accessible focus states, responsive grids, and real empty/loading/error states.

## Service boundaries

- PostgreSQL is owned exclusively by `store-api`; other services call its HTTP contracts, never its database.
- Redis stores events and recommendation activity behind explicit Redis key/channel contracts.
- Prices are integer minor units; checkout is transactional and idempotent.
