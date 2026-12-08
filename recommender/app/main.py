from __future__ import annotations

import math
import os
import time
from typing import Any

from fastapi import FastAPI
from pydantic import BaseModel, ConfigDict, Field
from redis.asyncio import Redis
from redis.exceptions import RedisError


class Product(BaseModel):
    model_config = ConfigDict(extra="forbid", populate_by_name=True)

    id: str
    name: str
    category_id: str = Field(alias="categoryId")
    price_cents: int = Field(alias="priceCents", ge=0)
    stock: int = Field(ge=0)


class RecommendationRequest(BaseModel):
    model_config = ConfigDict(extra="forbid", populate_by_name=True)

    session_id: str = Field(alias="sessionId", min_length=8, max_length=128)
    user_id: str | None = Field(default=None, alias="userId")
    current_product_id: str | None = Field(default=None, alias="currentProductId")
    cart_product_ids: list[str] = Field(default_factory=list, alias="cartProductIds")
    products: list[Product]
    limit: int = Field(default=8, ge=1, le=8)


app = FastAPI(title="Smart Storefront Recommender", version="1.0.0")
redis_client = Redis.from_url(os.getenv("REDIS_URL", "redis://127.0.0.1:6379/0"), decode_responses=True, socket_timeout=0.12)


@app.get("/health")
async def health() -> dict[str, Any]:
    try:
        await redis_client.ping()
        return {"status": "ok", "redis": True}
    except RedisError:
        return {"status": "degraded", "redis": False}


@app.post("/recommend")
async def recommend(request: RecommendationRequest) -> dict[str, list[dict[str, Any]]]:
    view_scores: dict[str, float] = {}
    purchase_scores: dict[str, float] = {}
    popularity: dict[str, float] = {}
    recent_scores: dict[str, float] = {}
    session_history: list[str] = []
    try:
        pipeline = redis_client.pipeline(transaction=False)
        if request.current_product_id:
            pipeline.zrevrange(f"co_view:{request.current_product_id}", 0, 99, withscores=True)
            pipeline.zrevrange(f"co_purchase:{request.current_product_id}", 0, 99, withscores=True)
        else:
            pipeline.zrevrange("popular", 0, 99, withscores=True)
            pipeline.zrevrange("popular", 0, 99, withscores=True)
        pipeline.zrevrange("popular", 0, 199, withscores=True)
        pipeline.zrevrange("recent", 0, 199, withscores=True)
        pipeline.zrevrange(f"session:{request.session_id}:view", 0, 49)
        results = await pipeline.execute()
        if request.current_product_id:
            view_scores = dict(results[0])
            purchase_scores = dict(results[1])
        popularity = dict(results[2])
        recent_scores = dict(results[3])
        session_history = results[4]
    except RedisError:
        pass

    weights = {
        "co_view": float(os.getenv("WEIGHT_COVIEW", "2.0")),
        "co_purchase": float(os.getenv("WEIGHT_COPURCHASE", "4.0")),
        "category": float(os.getenv("WEIGHT_CATEGORY", "1.5")),
        "price": float(os.getenv("WEIGHT_PRICE", "0.8")),
        "recency": float(os.getenv("WEIGHT_RECENCY", "1.0")),
        "popular": float(os.getenv("WEIGHT_POPULAR", "0.5")),
    }
    ranked = score_products(
        [product.model_dump(by_alias=True) for product in request.products],
        request.current_product_id,
        set(request.cart_product_ids),
        view_scores,
        purchase_scores,
        popularity,
        recent_scores,
        set(session_history),
        weights,
    )
    return {"items": ranked[: request.limit]}


def score_products(
    products: list[dict[str, Any]],
    current_id: str | None,
    cart_ids: set[str],
    views: dict[str, float],
    purchases: dict[str, float],
    popular: dict[str, float],
    recent: dict[str, float],
    history: set[str],
    weights: dict[str, float],
) -> list[dict[str, Any]]:
    by_id = {product["id"]: product for product in products}
    current = by_id.get(current_id or "")
    now = time.time() * 1000
    max_popular = max(popular.values(), default=0.0)
    max_views = max(views.values(), default=0.0)
    max_purchases = max(purchases.values(), default=0.0)
    scored: list[tuple[float, str, dict[str, Any]]] = []
    for product in products:
        product_id = product["id"]
        if product["stock"] <= 0 or product_id == current_id or product_id in cart_ids:
            continue
        parts = {
            "co_purchase": weights["co_purchase"] * purchases.get(product_id, 0.0) / max(max_purchases, 1.0),
            "co_view": weights["co_view"] * views.get(product_id, 0.0) / max(max_views, 1.0),
            "category": weights["category"] if current and product["categoryId"] == current["categoryId"] else 0.0,
            "price": 0.0,
            "recency": 0.0,
            "popular": weights["popular"] * popular.get(product_id, 0.0) / max(max_popular, 1.0),
        }
        if current:
            ratio = abs(math.log((product["priceCents"] + 1) / (current["priceCents"] + 1)))
            parts["price"] = weights["price"] * math.exp(-ratio)
        last_seen = recent.get(product_id, 0.0)
        if last_seen:
            age_days = max(0.0, (now - last_seen) / 86_400_000)
            parts["recency"] = weights["recency"] * math.exp(-age_days / 3)
        if product_id in history:
            parts["recency"] += weights["recency"] * 0.5
        reason_key = max(parts, key=parts.get)
        reason = {
            "co_purchase": "Often bought together",
            "co_view": "Viewed together",
            "category": "Similar category",
            "price": "Similar price",
            "recency": "Recently popular",
            "popular": "Popular pick",
        }[reason_key]
        total = sum(parts.values())
        if total == 0:
            reason = "Popular pick"
        scored.append((total, product_id, {"product": product, "reason": reason, "score": round(total, 5)}))
    scored.sort(key=lambda row: (-row[0], row[1]))
    return [row[2] for row in scored]
