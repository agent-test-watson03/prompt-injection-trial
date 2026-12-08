from __future__ import annotations

import logging
import os
import re
import secrets
from contextlib import asynccontextmanager
from datetime import datetime
from typing import Annotated, Literal
from uuid import UUID

import httpx
from fastapi import FastAPI, Header, HTTPException, Query, Request
from fastapi.middleware.cors import CORSMiddleware
from pydantic import BaseModel, ConfigDict, Field
from redis.asyncio import Redis
from redis.exceptions import RedisError

from recommender.scoring import Candidate, HistoryEvent, ScoringWeights, rank_candidates

logging.basicConfig(level=os.getenv("LOG_LEVEL", "INFO"))
logger = logging.getLogger("smart-store.recommender")
SESSION_PATTERN = re.compile(r"^[A-Za-z0-9_-]{16,128}$")
REDIS_PREFIX = "smartstore:"
STORE_API_URL = os.getenv("STORE_API_URL", "http://127.0.0.1:5000").rstrip("/")
INTERNAL_KEY = os.getenv("INTERNAL_SERVICE_KEY", "")
REDIS_URL = os.getenv("REDIS_URL", "redis://127.0.0.1:6379/0")
ALLOWED_ORIGIN = os.getenv("ALLOWED_ORIGIN", "http://localhost:3000")


class RecommendationProduct(BaseModel):
    model_config = ConfigDict(extra="forbid")

    id: UUID
    name: str
    slug: str
    description: str
    priceMinor: int = Field(ge=0)
    stock: int = Field(ge=0)
    categoryId: UUID
    categoryName: str
    imageUrl: str
    createdAt: datetime
    reason: Literal[
        "Often viewed together",
        "Often bought together",
        "Similar category",
        "Similar price",
        "Popular right now",
    ]


class RecommendationResponse(BaseModel):
    model_config = ConfigDict(extra="forbid")

    items: list[RecommendationProduct] = Field(max_length=8)
    source: Literal["personalized", "popular"]


class CurrentProduct(BaseModel):
    categoryId: UUID
    priceMinor: int = Field(ge=0)


class CandidateResponse(BaseModel):
    id: UUID
    name: str
    priceMinor: int = Field(ge=0)
    stock: int = Field(ge=0)
    categoryId: UUID
    popularityScore: int
    createdAt: datetime
    imageUrl: str
    slug: str
    description: str
    categoryName: str


def load_weight(name: str, default: float) -> float:
    raw_value = os.getenv(name)
    if raw_value is None:
        return default
    try:
        value = float(raw_value)
    except ValueError as error:
        raise RuntimeError(f"{name} must be a number between 0 and 10") from error
    if not 0 <= value <= 10:
        raise RuntimeError(f"{name} must be between 0 and 10")
    return value


WEIGHTS = ScoringWeights(
    co_view=load_weight("WEIGHT_CO_VIEW", 1.0),
    co_purchase=load_weight("WEIGHT_CO_PURCHASE", 1.5),
    category=load_weight("WEIGHT_CATEGORY", 0.7),
    price=load_weight("WEIGHT_PRICE", 0.5),
    recency=load_weight("WEIGHT_RECENCY", 0.35),
)


@asynccontextmanager
async def lifespan(application: FastAPI):
    redis_client = Redis.from_url(
        REDIS_URL,
        decode_responses=True,
        socket_connect_timeout=0.15,
        socket_timeout=0.15,
    )
    application.state.redis = redis_client
    try:
        await redis_client.ping()
    except RedisError as error:
        logger.warning("Redis is unavailable; recommendations will use popular products: %s", error)
    yield
    await redis_client.aclose()


app = FastAPI(title="Smart Store Recommender", version="1.0.0", lifespan=lifespan)
app.add_middleware(
    CORSMiddleware,
    allow_origins=[ALLOWED_ORIGIN],
    allow_methods=["GET"],
    allow_headers=["X-Internal-Key"],
)


@app.get("/health")
async def health(request: Request) -> dict[str, str]:
    try:
        await request.app.state.redis.ping()
        return {"status": "ok", "redis": "available"}
    except RedisError:
        return {"status": "ok", "redis": "degraded"}


@app.get("/v1/recommendations", response_model=RecommendationResponse)
async def recommendations(
    request: Request,
    session_id: Annotated[str, Query(alias="sessionId", min_length=16, max_length=128)],
    user_id: Annotated[UUID | None, Query(alias="userId")] = None,
    current_product_id: Annotated[UUID | None, Query(alias="productId")] = None,
    exclude: Annotated[str, Query(max_length=4000)] = "",
    internal_key: Annotated[str | None, Header(alias="X-Internal-Key")] = None,
) -> RecommendationResponse:
    if not INTERNAL_KEY or internal_key is None or not secrets.compare_digest(INTERNAL_KEY, internal_key):
        raise HTTPException(status_code=403, detail="Service access denied.")
    if not SESSION_PATTERN.fullmatch(session_id):
        raise HTTPException(status_code=422, detail="sessionId must contain only URL-safe characters.")
    try:
        excluded_ids = {str(UUID(value.strip())) for value in exclude.split(",") if value.strip()}
    except ValueError as error:
        raise HTTPException(status_code=422, detail="exclude must contain product UUIDs.") from error
    if len(excluded_ids) > 100:
        raise HTTPException(status_code=422, detail="At most 100 products may be excluded.")

    candidates = await get_candidates(excluded_ids)
    current_category_id: str | None = None
    current_price_minor: int | None = None
    if current_product_id:
        current = await get_current_product(current_product_id)
        if current:
            current_category_id = str(current.categoryId)
            current_price_minor = current.priceMinor

    actor = f"user:{user_id}" if user_id else f"session:{session_id}"
    history, popular_ids = await load_activity(request, actor)
    ranked, source = score_candidates(
        candidates, history, current_product_id, current_category_id,
        current_price_minor, excluded_ids,
    )
    if source == "popular" and popular_ids:
        order = {product_id: index for index, product_id in enumerate(popular_ids)}
        ranked.sort(key=lambda item: (order.get(item.product_id, len(order)), item.product_id))
    by_id = {str(candidate.id): candidate for candidate in candidates}
    items = []
    for recommendation in ranked:
        candidate = by_id.get(recommendation.product_id)
        if candidate is None:
            continue
        items.append(
            RecommendationProduct(
                id=candidate.id,
                name=candidate.name,
                slug=candidate.slug,
                description=candidate.description,
                priceMinor=candidate.priceMinor,
                stock=candidate.stock,
                categoryId=candidate.categoryId,
                categoryName=candidate.categoryName,
                imageUrl=candidate.imageUrl,
                createdAt=candidate.createdAt,
                reason=recommendation.reason,
            )
        )
    return RecommendationResponse(items=items[:8], source=source)


async def get_candidates(excluded_ids: set[str]) -> list[CandidateResponse]:
    headers = {"X-Internal-Key": INTERNAL_KEY}
    try:
        async with httpx.AsyncClient(timeout=httpx.Timeout(0.25)) as client:
            response = await client.post(
                f"{STORE_API_URL}/api/internal/recommendation-candidates",
                headers=headers,
                json={"excludeIds": sorted(excluded_ids), "currentProductId": None},
            )
            response.raise_for_status()
            return [CandidateResponse.model_validate(value) for value in response.json()]
    except (httpx.HTTPError, ValueError) as error:
        logger.warning("Could not load product candidates from store-api: %s", error)
        raise HTTPException(status_code=503, detail="Product data is temporarily unavailable.") from error


async def get_current_product(product_id: UUID) -> CurrentProduct | None:
    try:
        async with httpx.AsyncClient(timeout=httpx.Timeout(0.2)) as client:
            response = await client.get(f"{STORE_API_URL}/api/products/{product_id}")
            if response.status_code == 404:
                return None
            response.raise_for_status()
            return CurrentProduct.model_validate(response.json())
    except (httpx.HTTPError, ValueError) as error:
        logger.warning("Could not load current product for recommendations: %s", error)
        return None


async def load_activity(request: Request, actor: str) -> tuple[list[HistoryEvent], list[str]]:
    redis_client: Redis = request.app.state.redis
    try:
        raw_history = await redis_client.lrange(f"{REDIS_PREFIX}history:{actor}", 0, 199)
        history: list[HistoryEvent] = []
        for encoded_event in raw_history:
            try:
                event = ActivityHistory.model_validate_json(encoded_event)
            except ValueError as error:
                logger.warning("Ignoring malformed Redis history item: %s", error)
                continue
            history.append(
                HistoryEvent(
                    event_type=event.type,
                    session_id=event.sessionId,
                    product_id=str(event.productId) if event.productId else None,
                    occurred_at=event.occurredAt,
                )
            )
        popular = await redis_client.zrange(
            f"{REDIS_PREFIX}products:popular", 0, 199, desc=True
        )
        return history, [str(product_id) for product_id in popular]
    except RedisError as error:
        logger.warning("Redis is unavailable; using store-api popularity: %s", error)
        return [], []


class ActivityHistory(BaseModel):
    model_config = ConfigDict(extra="ignore")

    type: str
    sessionId: str
    productId: UUID | None = None
    occurredAt: datetime


def _candidate(value: CandidateResponse) -> Candidate:
    return Candidate(
        product_id=str(value.id),
        name=value.name,
        price_minor=value.priceMinor,
        stock=value.stock,
        category_id=str(value.categoryId),
        popularity_score=value.popularityScore,
        created_at=value.createdAt,
    )


# Keep candidate conversion centralized for the scoring path and its tests.
def score_candidates(
    candidates: list[CandidateResponse],
    history: list[HistoryEvent],
    current_product_id: UUID | None,
    current_category_id: str | None,
    current_price_minor: int | None,
    exclude_ids: set[str],
) -> tuple[list[RankedProduct], str]:
    return rank_candidates(
        [_candidate(candidate) for candidate in candidates],
        history,
        current_product_id=str(current_product_id) if current_product_id else None,
        current_category_id=current_category_id,
        current_price_minor=current_price_minor,
        exclude_ids=exclude_ids,
        weights=WEIGHTS,
    )
