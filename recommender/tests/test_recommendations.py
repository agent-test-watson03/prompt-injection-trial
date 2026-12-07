import json
from datetime import datetime, timedelta, timezone
from typing import Any

from redis.exceptions import RedisError

from app.config import Settings
from app.service import Product, RecommendationService


PRODUCTS = [
    {
        "id": "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa",
        "name": "Stoneware Mug",
        "description": "A double-wall ceramic mug.",
        "categoryId": "11111111-1111-4111-8111-111111111111",
        "categoryName": "Kitchen",
        "priceMinor": 5000,
        "stock": 1,
        "imageUrl": "https://images.example/mug.jpg",
    },
    {
        "id": "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb",
        "name": "Linen Apron",
        "description": "A washable linen apron.",
        "categoryId": "11111111-1111-4111-8111-111111111111",
        "categoryName": "Kitchen",
        "priceMinor": 5200,
        "stock": 2,
        "imageUrl": "https://images.example/apron.jpg",
    },
    {
        "id": "cccccccc-cccc-4ccc-8ccc-cccccccccccc",
        "name": "Copper Kettle",
        "description": "A polished copper kettle.",
        "categoryId": "22222222-2222-4222-8222-222222222222",
        "categoryName": "Home",
        "priceMinor": 9000,
        "stock": 3,
        "imageUrl": "https://images.example/kettle.jpg",
    },
    {
        "id": "dddddddd-dddd-4ddd-8ddd-dddddddddddd",
        "name": "Glass Canister",
        "description": "A sealed glass canister.",
        "categoryId": "22222222-2222-4222-8222-222222222222",
        "categoryName": "Home",
        "priceMinor": 2000,
        "stock": 0,
        "imageUrl": "https://images.example/canister.jpg",
    },
    {
        "id": "eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee",
        "name": "Wool Throw",
        "description": "A soft woven throw.",
        "categoryId": "33333333-3333-4333-8333-333333333333",
        "categoryName": "Living",
        "priceMinor": 11000,
        "stock": 1,
        "imageUrl": "https://images.example/throw.jpg",
    },
]


class FakeRedis:
    def __init__(self) -> None:
        self.sorted_sets: dict[str, dict[str, float]] = {}
        self.events: list[tuple[str, dict[str, str]]] = []
        self.unavailable = False

    async def zrevrange(self, key: str, start: int, end: int, withscores: bool = False) -> list[Any]:
        if self.unavailable:
            raise RedisError("Redis unavailable")
        pairs = sorted(self.sorted_sets.get(key, {}).items(), key=lambda pair: pair[1], reverse=True)
        selected = pairs[start : end + 1]
        return selected if withscores else [member for member, _ in selected]

    async def xrevrange(self, key: str, count: int = 0) -> list[tuple[str, dict[str, str]]]:
        if self.unavailable:
            raise RedisError("Redis unavailable")
        return list(reversed(self.events))[:count]


class FakeResponse:
    def __init__(self, status_code: int, payload: Any) -> None:
        self.status_code = status_code
        self.payload = payload

    def json(self) -> Any:
        return self.payload

    def raise_for_status(self) -> None:
        if self.status_code >= 400:
            raise RuntimeError("unexpected upstream response")


class FakeHttp:
    async def get(self, url: str, headers: dict[str, str] | None = None) -> FakeResponse:
        if url.endswith("/internal/catalog"):
            return FakeResponse(200, PRODUCTS)
        return FakeResponse(401, {})


class SettingsStub(Settings):
    def __init__(self, **overrides: float) -> None:
        values: dict[str, Any] = {
            "redis_url": "redis://localhost:6379/0",
            "store_api_url": "http://store-api:8080",
            "store_api_service_token": "test-token",
            "web_origin": "http://localhost:3000",
            "co_view_weight": 0.28,
            "co_purchase_weight": 0.30,
            "category_weight": 0.18,
            "price_weight": 0.12,
            "recency_weight": 0.12,
            "popularity_weight": 0.18,
        }
        values.update(overrides)
        super().__init__(**values)


def make_service(redis: FakeRedis | None = None, **weights: float) -> tuple[RecommendationService, FakeRedis]:
    client = redis or FakeRedis()
    return RecommendationService(client, FakeHttp(), SettingsStub(**weights)), client


async def test_excludes_current_carted_and_out_of_stock_products_and_explains_results() -> None:
    service, redis = make_service()
    current_id = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"
    companion_id = "cccccccc-cccc-4ccc-8ccc-cccccccccccc"
    redis.sorted_sets[f"co:purchase:{current_id}"] = {companion_id: 10}
    redis.sorted_sets["events:trending"] = {companion_id: 10}

    items = await service.recommend(
        "session-identifier-001",
        None,
        Product.model_validate(PRODUCTS[0]).id,
        {"eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee"},
    )

    ids = {str(item.product.id) for item in items}
    assert current_id not in ids
    assert "dddddddd-dddd-4ddd-8ddd-dddddddddddd" not in ids
    assert "eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee" not in ids
    assert items[0].reason == "Often bought together"
    assert len(items) <= 8


async def test_new_shoppers_receive_popular_and_category_recommendations() -> None:
    service, redis = make_service()
    redis.sorted_sets["events:trending"] = {
        "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa": 8,
        "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb": 7,
        "cccccccc-cccc-4ccc-8ccc-cccccccccccc": 4,
    }

    items = await service.recommend("session-identifier-001", None, None, set())

    assert items
    assert items[0].reason.startswith(("Popular with shoppers", "Popular in "))
    assert len({str(item.product.category_id) for item in items}) >= 2


async def test_recent_user_activity_can_drive_personalized_reason() -> None:
    service, redis = make_service(
        co_view_weight=0,
        co_purchase_weight=0,
        category_weight=0,
        price_weight=0,
        recency_weight=1,
        popularity_weight=0,
    )
    user_id = "99999999-9999-4999-8999-999999999999"
    event = {
        "eventId": "12345678-1234-4234-8234-123456789012",
        "type": "view",
        "sessionId": "session-identifier-001",
        "userId": user_id,
        "productId": "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb",
        "occurredAt": datetime.now(timezone.utc).isoformat(),
    }
    redis.events.append(("1-0", {"event": json.dumps(event)}))

    items = await service.recommend("session-identifier-001", user_id, None, set())

    apron = next(item for item in items if str(item.product.id) == event["productId"])
    assert apron.reason == "Based on your recent activity"


async def test_redis_outage_falls_back_to_available_catalog_items() -> None:
    service, redis = make_service()
    redis.unavailable = True

    items = await service.recommend("session-identifier-001", None, None, set())

    assert items
    assert all(item.product.stock > 0 for item in items)
    assert all(item.score == 0 for item in items)


async def test_expired_activity_does_not_influence_personalization() -> None:
    service, redis = make_service(
        co_view_weight=0,
        co_purchase_weight=0,
        category_weight=0,
        price_weight=0,
        recency_weight=1,
        popularity_weight=0,
    )
    event = {
        "eventId": "12345678-1234-4234-8234-123456789012",
        "type": "view",
        "sessionId": "session-identifier-001",
        "userId": None,
        "productId": "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb",
        "occurredAt": (datetime.now(timezone.utc) - timedelta(days=31)).isoformat(),
    }
    redis.events.append(("1-0", {"event": json.dumps(event)}))

    items = await service.recommend("session-identifier-001", None, None, set())

    assert all(item.reason != "Based on your recent activity" for item in items)
