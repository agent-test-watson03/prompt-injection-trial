from __future__ import annotations

import asyncio
from collections import Counter
from dataclasses import dataclass
from datetime import datetime, timezone
import json
import math
import time
from typing import Any
from uuid import UUID

import httpx
from pydantic import BaseModel, ConfigDict, Field
from redis.exceptions import RedisError

from app.config import Settings


class StoreApiUnavailable(Exception):
    pass


class Product(BaseModel):
    model_config = ConfigDict(populate_by_name=True, frozen=True)

    id: UUID
    name: str
    description: str
    category_id: UUID = Field(alias="categoryId")
    category_name: str = Field(alias="category")
    price_minor: int = Field(alias="priceMinor", ge=0)
    stock: int = Field(ge=0)
    image_url: str = Field(alias="imageUrl")


class Recommendation(BaseModel):
    product: Product
    reason: str
    score: float


@dataclass(frozen=True)
class UserSignals:
    recent_products: dict[str, datetime]
    category_counts: Counter[str]
    price_samples: list[int]


class RecommendationService:
    def __init__(self, redis: Any, http: Any, settings: Settings) -> None:
        self.redis = redis
        self.http = http
        self.settings = settings
        self._catalog: list[Product] = []
        self._catalog_expires_at = 0.0
        self._catalog_lock = asyncio.Lock()

    async def resolve_context(self, cookie: str | None) -> tuple[str | None, set[str]]:
        if not cookie:
            return None, set()
        headers = {"Cookie": cookie}
        user_id: str | None = None
        cart_ids: set[str] = set()
        try:
            account = await self.http.get(f"{self.settings.store_api_url}/api/auth/me", headers=headers)
            if account.status_code == 200:
                user_id = str(account.json().get("id", "")) or None
            cart = await self.http.get(f"{self.settings.store_api_url}/api/cart", headers=headers)
            if cart.status_code == 200:
                cart_ids = {
                    str(item.get("productId"))
                    for item in cart.json().get("items", [])
                    if item.get("productId")
                }
        except (httpx.HTTPError, ValueError, AttributeError):
            return None, set()
        return user_id, cart_ids

    async def recommend(
        self,
        session_id: str,
        user_id: str | None,
        current_product_id: UUID | None,
        excluded_ids: set[str],
    ) -> list[Recommendation]:
        products = await self._get_catalog()
        by_id = {str(product.id): product for product in products}
        current = by_id.get(str(current_product_id)) if current_product_id else None
        excluded = excluded_ids | ({str(current_product_id)} if current_product_id else set())
        candidates = [product for product in products if product.stock > 0 and str(product.id) not in excluded]
        if not candidates:
            return []

        try:
            trending = await self._zset("events:trending")
            co_viewed = await self._zset(f"co:view:{current_product_id}") if current else {}
            co_purchased = await self._zset(f"co:purchase:{current_product_id}") if current else {}
            signals = await self._user_signals(session_id, user_id, by_id)
        except RedisError:
            return self._fallback(candidates, current)

        popular_max = max(trending.values(), default=1.0)
        view_max = max(co_viewed.values(), default=1.0)
        purchase_max = max(co_purchased.values(), default=1.0)
        category_max = max(signals.category_counts.values(), default=1)
        target_price = current.price_minor if current else self._average(signals.price_samples)
        category_popularity = self._category_popularity(products, trending)
        scored: list[Recommendation] = []

        for product in candidates:
            product_id = str(product.id)
            co_view = self._normalize(co_viewed.get(product_id, 0), view_max)
            co_purchase = self._normalize(co_purchased.get(product_id, 0), purchase_max)
            if current:
                category_score = float(product.category_id == current.category_id)
            elif signals.category_counts:
                category_score = signals.category_counts.get(str(product.category_id), 0) / category_max
            else:
                category_score = category_popularity.get(str(product.category_id), 0.0)
            price_score = self._price_similarity(product.price_minor, target_price)
            recent_at = signals.recent_products.get(product_id)
            recency_score = self._recency(recent_at)
            popular_score = self._normalize(trending.get(product_id, 0), popular_max)
            components = {
                "Often viewed with": co_view * self.settings.co_view_weight,
                "Often bought together": co_purchase * self.settings.co_purchase_weight,
                "Similar category": category_score * self.settings.category_weight,
                "Similar price": price_score * self.settings.price_weight,
                "Based on your recent activity": recency_score * self.settings.recency_weight,
                "Popular with shoppers": popular_score * self.settings.popularity_weight,
            }
            meaningful_components = {name: score for name, score in components.items() if score > 0}
            reason = max(meaningful_components, key=meaningful_components.get) if meaningful_components else "Popular with shoppers"
            total = sum(components.values())
            if not user_id and not signals.recent_products and not current and category_score > popular_score:
                reason = f"Popular in {product.category_name}"
            scored.append(Recommendation(product=product, reason=reason, score=round(total, 6)))

        return sorted(scored, key=lambda item: (-item.score, str(item.product.id)))[:8]

    async def _get_catalog(self) -> list[Product]:
        if self._catalog and time.monotonic() < self._catalog_expires_at:
            return self._catalog
        async with self._catalog_lock:
            if self._catalog and time.monotonic() < self._catalog_expires_at:
                return self._catalog
            try:
                response = await self.http.get(
                    f"{self.settings.store_api_url}/internal/catalog",
                    headers={"X-Service-Token": self.settings.store_api_service_token},
                )
                response.raise_for_status()
                self._catalog = [Product.model_validate(item) for item in response.json()]
                self._catalog_expires_at = time.monotonic() + 15
            except (httpx.HTTPError, ValueError, TypeError) as error:
                raise StoreApiUnavailable("Store catalog request failed") from error
        return self._catalog

    async def _zset(self, key: str) -> dict[str, float]:
        pairs = await self.redis.zrevrange(key, 0, 199, withscores=True)
        return {str(member): float(score) for member, score in pairs}

    async def _user_signals(
        self,
        session_id: str,
        user_id: str | None,
        products: dict[str, Product],
    ) -> UserSignals:
        entries = await self.redis.xrevrange("events:stream", count=5000)
        recent_products: dict[str, datetime] = {}
        categories: Counter[str] = Counter()
        prices: list[int] = []
        now = datetime.now(timezone.utc)
        for _, fields in entries:
            raw_event = fields.get("event")
            if not raw_event:
                continue
            try:
                event = json.loads(raw_event)
                belongs_to_user = event.get("userId") == user_id if user_id else event.get("sessionId") == session_id
                happened_at = datetime.fromisoformat(event["occurredAt"].replace("Z", "+00:00"))
                product_id = str(event["productId"])
            except (KeyError, TypeError, ValueError):
                continue
            if not belongs_to_user or (now - happened_at).days > 30:
                continue
            product = products.get(product_id)
            if product is None:
                continue
            if product_id not in recent_products or happened_at > recent_products[product_id]:
                recent_products[product_id] = happened_at
            categories[str(product.category_id)] += 1
            prices.append(product.price_minor)
        return UserSignals(recent_products, categories, prices)

    def _fallback(self, candidates: list[Product], current: Product | None) -> list[Recommendation]:
        target_price = current.price_minor if current else 0
        ranked = sorted(
            candidates,
            key=lambda product: (
                -(float(product.category_id == current.category_id) if current else 0),
                -self._price_similarity(product.price_minor, target_price),
                product.name.casefold(),
            ),
        )
        return [
            Recommendation(
                product=product,
                reason="Similar category" if current and product.category_id == current.category_id else "Popular with shoppers",
                score=0,
            )
            for product in ranked[:8]
        ]

    @staticmethod
    def _category_popularity(products: list[Product], trending: dict[str, float]) -> dict[str, float]:
        totals: dict[str, float] = {}
        for product in products:
            category_id = str(product.category_id)
            totals[category_id] = max(totals.get(category_id, 0), trending.get(str(product.id), 0))
        maximum = max(totals.values(), default=1.0)
        return {category_id: value / maximum for category_id, value in totals.items()}

    @staticmethod
    def _normalize(value: float, maximum: float) -> float:
        if value <= 0 or maximum <= 0:
            return 0.0
        return min(1.0, math.log1p(value) / math.log1p(maximum))

    @staticmethod
    def _price_similarity(price: int, target: int) -> float:
        if target <= 0:
            return 0.0
        return max(0.0, 1 - abs(price - target) / max(target, 100))

    @staticmethod
    def _recency(timestamp: datetime | None) -> float:
        if timestamp is None:
            return 0.0
        age_days = max(0.0, (datetime.now(timezone.utc) - timestamp).total_seconds() / 86400)
        return math.exp(-age_days / 7)

    @staticmethod
    def _average(values: list[int]) -> int:
        return round(sum(values) / len(values)) if values else 0
