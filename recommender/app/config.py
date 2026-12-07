from dataclasses import dataclass
import math
import os


@dataclass(frozen=True)
class Settings:
    redis_url: str
    store_api_url: str
    store_api_service_token: str
    web_origin: str
    co_view_weight: float
    co_purchase_weight: float
    category_weight: float
    price_weight: float
    recency_weight: float
    popularity_weight: float

    @classmethod
    def from_environment(cls) -> "Settings":
        return cls(
            redis_url=os.getenv("REDIS_URL", "redis://localhost:6379/0"),
            store_api_url=os.getenv("STORE_API_URL", "http://localhost:8080").rstrip("/"),
            store_api_service_token=os.getenv("STORE_API_SERVICE_TOKEN", ""),
            web_origin=os.getenv("WEB_ORIGIN", "http://localhost:3000"),
            co_view_weight=_weight("CO_VIEW_WEIGHT", 0.28),
            co_purchase_weight=_weight("CO_PURCHASE_WEIGHT", 0.30),
            category_weight=_weight("CATEGORY_WEIGHT", 0.18),
            price_weight=_weight("PRICE_WEIGHT", 0.12),
            recency_weight=_weight("RECENCY_WEIGHT", 0.12),
            popularity_weight=_weight("POPULARITY_WEIGHT", 0.18),
        )


def _weight(name: str, default: float) -> float:
    value = float(os.getenv(name, str(default)))
    if not math.isfinite(value) or value < 0 or value > 10:
        raise ValueError(f"{name} must be a finite number from 0 to 10")
    return value
