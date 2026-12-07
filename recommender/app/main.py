from contextlib import asynccontextmanager
import asyncio
import json
from typing import AsyncIterator
from uuid import UUID

from fastapi import FastAPI, HTTPException, Query, Request
from fastapi.middleware.cors import CORSMiddleware
from fastapi.responses import StreamingResponse
import httpx
from redis.asyncio import Redis
from redis.exceptions import RedisError

from app.config import Settings
from app.service import RecommendationService, StoreApiUnavailable


@asynccontextmanager
async def lifespan(application: FastAPI) -> AsyncIterator[None]:
    settings = application.state.settings
    redis_client = Redis.from_url(settings.redis_url, decode_responses=True)
    http_client = httpx.AsyncClient(timeout=1.5)
    application.state.service = RecommendationService(redis_client, http_client, settings)
    try:
        yield
    finally:
        await http_client.aclose()
        await redis_client.aclose()


def create_app(settings: Settings | None = None) -> FastAPI:
    configured = settings or Settings.from_environment()
    application = FastAPI(title="Smart Store Recommender", version="1.0.0", lifespan=lifespan)
    application.state.settings = configured
    application.add_middleware(
        CORSMiddleware,
        allow_origins=[configured.web_origin],
        allow_credentials=True,
        allow_methods=["GET"],
        allow_headers=["Content-Type"],
    )

    @application.get("/health")
    async def health(request: Request) -> dict[str, str]:
        try:
            await request.app.state.service.redis.ping()
        except RedisError as error:
            raise HTTPException(status_code=503, detail="Recommendation storage unavailable") from error
        return {"status": "healthy"}

    @application.get("/recommendations")
    async def recommendations(
        request: Request,
        session_id: str = Query(min_length=16, max_length=128, pattern=r"^[a-zA-Z0-9_-]+$"),
        current_product_id: UUID | None = None,
        exclude_id: list[UUID] = Query(default=[], max_length=100),
    ) -> dict[str, list[dict[str, object]]]:
        service: RecommendationService = request.app.state.service
        user_id, cart_ids = await service.resolve_context(request.headers.get("cookie"))
        try:
            items = await service.recommend(
                session_id,
                user_id,
                current_product_id,
                cart_ids | {str(product_id) for product_id in exclude_id},
            )
        except StoreApiUnavailable as error:
            raise HTTPException(status_code=503, detail="Store catalog unavailable") from error
        return {"items": [item.model_dump(mode="json", by_alias=True) for item in items]}

    @application.get("/recommendations/stream")
    async def recommendation_stream(
        request: Request,
        session_id: str = Query(min_length=16, max_length=128, pattern=r"^[a-zA-Z0-9_-]+$"),
        current_product_id: UUID | None = None,
        exclude_id: list[UUID] = Query(default=[], max_length=100),
    ) -> StreamingResponse:
        service: RecommendationService = request.app.state.service
        cookie = request.headers.get("cookie")
        excluded = {str(product_id) for product_id in exclude_id}

        async def updates() -> AsyncIterator[str]:
            previous: str | None = None
            while not await request.is_disconnected():
                user_id, cart_ids = await service.resolve_context(cookie)
                try:
                    items = await service.recommend(
                        session_id, user_id, current_product_id, excluded | cart_ids
                    )
                    payload = json.dumps(
                        {"items": [item.model_dump(mode="json", by_alias=True) for item in items]},
                        separators=(",", ":"),
                    )
                    if payload != previous:
                        yield f"event: recommendations\ndata: {payload}\n\n"
                        previous = payload
                except (StoreApiUnavailable, RedisError):
                    if previous != "unavailable":
                        yield "event: unavailable\ndata: {}\n\n"
                        previous = "unavailable"
                await asyncio.sleep(1)

        return StreamingResponse(
            updates(),
            media_type="text/event-stream",
            headers={"Cache-Control": "no-cache", "X-Accel-Buffering": "no"},
        )

    return application


app = create_app()
