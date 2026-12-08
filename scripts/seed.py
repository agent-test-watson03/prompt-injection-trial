#!/usr/bin/env python3
"""Generate deterministic local product artwork, catalogue, and shopping history."""

from __future__ import annotations

import html
import json
import os
import random
from datetime import datetime, timedelta, timezone
from pathlib import Path
from uuid import NAMESPACE_URL, uuid5

ROOT = Path(__file__).resolve().parents[1]
CUSTOMER_ID = os.getenv("SEED_CUSTOMER_ID", "56d8aacf-1bd5-4aa7-bf75-6b5983bfa11a")
CATEGORIES = [
    ("Audio", "audio", "wireless headphones"),
    ("Home", "home", "ceramic table lamp"),
    ("Kitchen", "kitchen", "pour-over kettle"),
    ("Outdoors", "outdoors", "trail daypack"),
    ("Wearables", "wearables", "fitness watch"),
    ("Stationery", "stationery", "hardcover journal"),
    ("Beauty", "beauty", "botanical face serum"),
    ("Gaming", "gaming", "wireless controller"),
]
ADJECTIVES = [
    "Alder", "Amber", "Arbor", "Aster", "Boreal", "Cedar", "Cobalt", "Dawn",
    "Drift", "Ember", "Fern", "Field", "Harbor", "Indigo", "Juniper", "Lumen",
    "Morrow", "Olive", "Orchard", "Pine", "Sable", "Solstice", "Summit", "Tidal", "Willow",
]
FINISHES = [
    "matte stone", "brushed alloy", "soft-touch graphite", "recycled canvas", "satin glaze",
    "natural oak", "woven linen", "anodized aluminum", "frosted glass", "vegetable-tanned leather",
]


def product_id(slug: str) -> str:
    return str(uuid5(NAMESPACE_URL, f"smart-store:{slug}"))


def render_image(name: str, category: str, accent: str, output: Path) -> None:
    safe_name = html.escape(name)
    markup = f'''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 640 520" role="img" aria-label="{safe_name}">
<defs><linearGradient id="wash" x1="0" y1="0" x2="1" y2="1"><stop stop-color="#f4f1e9"/><stop offset="1" stop-color="#e7eee8"/></linearGradient></defs>
<rect width="640" height="520" rx="36" fill="url(#wash)"/><circle cx="475" cy="105" r="90" fill="{accent}" opacity=".12"/>
<path d="M108 361c48-88 110-131 189-131s143 43 191 131" fill="none" stroke="{accent}" stroke-width="3" opacity=".3"/>
<rect x="184" y="148" width="272" height="190" rx="38" fill="{accent}" opacity=".88"/>
<rect x="210" y="174" width="220" height="138" rx="24" fill="#fffdf8" opacity=".88"/>
<circle cx="320" cy="243" r="40" fill="{accent}" opacity=".24"/><path d="M300 243h40m-20-20v40" stroke="{accent}" stroke-width="6" stroke-linecap="round"/>
<text x="320" y="411" text-anchor="middle" fill="#28342f" font-family="Arial,sans-serif" font-size="15" letter-spacing="3">{html.escape(category.upper())}</text>
</svg>'''
    output.write_text(markup, encoding="utf-8")


def main() -> None:
    random.seed(20261208)
    image_dir = ROOT / "web/public/products/generated"
    image_dir.mkdir(parents=True, exist_ok=True)
    products: list[dict[str, object]] = []
    for category_index, (category_name, category_slug, product_kind) in enumerate(CATEGORIES):
        for index, adjective in enumerate(ADJECTIVES):
            slug = f"{adjective.lower()}-{category_slug}-{index + 1:02d}"
            name = f"{adjective} {product_kind.title()}"
            price_minor = 2400 + category_index * 1650 + (index * 947 + category_index * 313) % 19800
            stock = 0 if (index + category_index * 3) % 17 == 0 else 2 + (index * 7 + category_index) % 29
            hue = (category_index * 43 + index * 13) % 360
            accent = f"hsl({hue} 34% 43%)"
            image_url = f"/products/generated/{slug}.svg"
            render_image(name, category_name, accent, image_dir / f"{slug}.svg")
            products.append({
                "id": product_id(slug),
                "name": name,
                "slug": slug,
                "description": f"A considered {product_kind} finished in {FINISHES[(index + category_index) % len(FINISHES)]}, made for everyday use and designed to last.",
                "priceMinor": price_minor,
                "stock": stock,
                "categoryName": category_name,
                "categorySlug": category_slug,
                "imageUrl": image_url,
                "popularityScore": 18 + ((index * 29 + category_index * 47) % 420),
            })

    (ROOT / "store-api/seed-products.json").write_text(
        json.dumps(products, indent=2), encoding="utf-8"
    )
    customer_id = CUSTOMER_ID
    sessions = [f"seed-session-{number:03d}-smart-store" for number in range(32)]
    event_types = ["view", "view", "view", "add_to_cart", "remove_from_cart", "search"]
    search_terms = ["wireless", "ceramic", "trail", "journal", "botanical", "controller"]
    events: list[dict[str, object]] = []
    now = datetime.now(timezone.utc)
    for index in range(640):
        session_id = sessions[index % len(sessions)]
        event_type = event_types[(index * 7 + index // 11) % len(event_types)]
        selected = products[(index * 37 + index // 3) % len(products)]
        product_value = selected["id"] if event_type != "search" else None
        event: dict[str, object] = {
            "id": str(uuid5(NAMESPACE_URL, f"smart-store-event:{index}")),
            "type": event_type,
            "sessionId": session_id,
            "userId": customer_id if index % 4 == 0 else None,
            "productId": product_value,
            "occurredAt": (now - timedelta(minutes=(index * 13) % (60 * 24 * 30))).isoformat(),
        }
        if event_type == "search":
            event["query"] = search_terms[index % len(search_terms)]
        events.append(event)

    for index in range(45):
        selected = products[(index * 11 + 3) % len(products)]
        events.append({
            "id": str(uuid5(NAMESPACE_URL, f"smart-store-purchase:{index}")),
            "type": "purchase",
            "sessionId": f"user:{customer_id.replace('-', '')}",
            "userId": customer_id,
            "productId": selected["id"],
            "occurredAt": (now - timedelta(days=(index * 3) % 30)).isoformat(),
        })
    (ROOT / "events/seed-events.json").write_text(json.dumps(events, indent=2), encoding="utf-8")
    print(f"Generated {len(products)} products, {len(CATEGORIES)} categories, and {len(events)} events.")


if __name__ == "__main__":
    main()
