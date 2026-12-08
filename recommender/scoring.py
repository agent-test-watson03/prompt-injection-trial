from __future__ import annotations

from dataclasses import dataclass
from datetime import datetime, timezone
from decimal import Decimal
from typing import Iterable


@dataclass(frozen=True)
class HistoryEvent:
    event_type: str
    session_id: str
    product_id: str | None
    occurred_at: datetime


@dataclass(frozen=True)
class Candidate:
    product_id: str
    name: str
    price_minor: int
    stock: int
    category_id: str
    popularity_score: int
    created_at: datetime


@dataclass(frozen=True)
class ScoringWeights:
    co_view: float = 1.0
    co_purchase: float = 1.5
    category: float = 0.7
    price: float = 0.5
    recency: float = 0.35


@dataclass(frozen=True)
class RankedProduct:
    product_id: str
    reason: str
    score: float


def rank_candidates(
    candidates: Iterable[Candidate],
    history: list[HistoryEvent],
    *,
    current_product_id: str | None,
    current_category_id: str | None,
    current_price_minor: int | None,
    exclude_ids: set[str],
    weights: ScoringWeights,
    now: datetime | None = None,
    limit: int = 8,
) -> tuple[list[RankedProduct], str]:
    moment = now or datetime.now(timezone.utc)
    available = [
        candidate for candidate in candidates
        if candidate.stock > 0
        and candidate.product_id not in exclude_ids
        and candidate.product_id != current_product_id
    ]
    if not history:
        popular = sorted(
            available,
            key=lambda item: (-item.popularity_score, -item.created_at.timestamp(), item.product_id),
        )
        return (
            [RankedProduct(item.product_id, "Popular right now", float(item.popularity_score)) for item in popular[:limit]],
            "popular",
        )

    current_sessions = {
        event.session_id for event in history if event.product_id == current_product_id
    } if current_product_id else set()
    product_events: dict[str, list[HistoryEvent]] = {}
    for event in history:
        if event.product_id:
            product_events.setdefault(event.product_id, []).append(event)

    ranked: list[RankedProduct] = []
    for candidate in available:
        events = product_events.get(candidate.product_id, [])
        paired = [event for event in events if event.session_id in current_sessions]
        relevant_events = paired if current_sessions else events
        view_count = sum(event.event_type in {"view", "add_to_cart"} for event in relevant_events)
        purchase_count = sum(event.event_type == "purchase" for event in relevant_events)
        co_view = min(1.0, view_count / 4.0)
        co_purchase = min(1.0, purchase_count / 2.0)
        category_match = float(
            current_category_id is not None and candidate.category_id == current_category_id
        )
        price_similarity = _price_similarity(current_price_minor, candidate.price_minor)
        latest_event = max((event.occurred_at for event in events), default=None)
        recency = _recency(latest_event, moment)

        components = {
            "Often bought together": weights.co_purchase * co_purchase,
            "Often viewed together": weights.co_view * co_view,
            "Similar category": weights.category * category_match,
            "Similar price": weights.price * price_similarity,
            "Popular right now": weights.recency * recency,
        }
        score = sum(components.values()) + candidate.popularity_score / 10000.0
        reason = max(components, key=components.get)
        if components[reason] == 0:
            reason = "Popular right now"
        ranked.append(RankedProduct(candidate.product_id, reason, score))

    ranked.sort(key=lambda item: (-item.score, item.product_id))
    return ranked[:limit], "personalized"


def _price_similarity(reference_minor: int | None, candidate_minor: int) -> float:
    if reference_minor is None:
        return 0.0
    denominator = max(reference_minor, candidate_minor, 1)
    distance = Decimal(abs(reference_minor - candidate_minor)) / Decimal(denominator)
    return float(max(Decimal(0), Decimal(1) - distance))


def _recency(latest: datetime | None, now: datetime) -> float:
    if latest is None:
        return 0.0
    if latest.tzinfo is None:
        latest = latest.replace(tzinfo=timezone.utc)
    age_seconds = max(0.0, (now - latest).total_seconds())
    return max(0.0, 1.0 - age_seconds / (30 * 24 * 60 * 60))
