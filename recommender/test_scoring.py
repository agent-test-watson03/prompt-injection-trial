from datetime import datetime, timezone

from recommender.scoring import Candidate, HistoryEvent, ScoringWeights, rank_candidates

NOW = datetime(2026, 12, 8, tzinfo=timezone.utc)
CURRENT_ID = "10000000-0000-4000-8000-000000000001"
COVIEW_ID = "10000000-0000-4000-8000-000000000002"
COPURCHASE_ID = "10000000-0000-4000-8000-000000000003"
POPULAR_ID = "10000000-0000-4000-8000-000000000004"


def candidate(
    product_id: str,
    *,
    price_minor: int = 5000,
    stock: int = 3,
    category_id: str = "20000000-0000-4000-8000-000000000001",
    popularity_score: int = 10,
) -> Candidate:
    return Candidate(
        product_id=product_id,
        name="Sample product",
        price_minor=price_minor,
        stock=stock,
        category_id=category_id,
        popularity_score=popularity_score,
        created_at=NOW,
    )


def event(event_type: str, product_id: str, session_id: str = "session-0000000001") -> HistoryEvent:
    return HistoryEvent(event_type, session_id, product_id, NOW)


def test_personalized_scoring_uses_co_view_and_co_purchase_signals() -> None:
    products = [candidate(COVIEW_ID), candidate(COPURCHASE_ID)]
    history = [
        event("view", CURRENT_ID),
        event("view", COVIEW_ID),
        event("purchase", COPURCHASE_ID),
    ]

    ranked, source = rank_candidates(
        products,
        history,
        current_product_id=CURRENT_ID,
        current_category_id="different-category",
        current_price_minor=15000,
        exclude_ids=set(),
        weights=ScoringWeights(co_view=0.5, co_purchase=4.0, category=0, price=0, recency=0),
        now=NOW,
    )

    assert source == "personalized"
    assert ranked[0].product_id == COPURCHASE_ID
    assert ranked[0].reason == "Often bought together"
    assert ranked[1].product_id == COVIEW_ID
    assert ranked[1].reason == "Often viewed together"


def test_category_and_integer_price_similarity_produce_reasons() -> None:
    products = [
        candidate(COVIEW_ID, category_id="20000000-0000-4000-8000-000000000001"),
        candidate(COPURCHASE_ID, price_minor=5100, category_id="different-category"),
    ]
    ranked, _ = rank_candidates(
        products,
        [event("view", CURRENT_ID)],
        current_product_id=CURRENT_ID,
        current_category_id="20000000-0000-4000-8000-000000000001",
        current_price_minor=5000,
        exclude_ids=set(),
        weights=ScoringWeights(co_view=0, co_purchase=0, category=1.5, price=1.0, recency=0),
        now=NOW,
    )

    assert ranked[0].reason == "Similar category"
    assert ranked[1].reason == "Similar price"


def test_popular_fallback_excludes_unavailable_current_and_carted_products() -> None:
    products = [
        candidate(CURRENT_ID, popularity_score=100),
        candidate(COVIEW_ID, popularity_score=60),
        candidate(COPURCHASE_ID, stock=0, popularity_score=90),
        candidate(POPULAR_ID, popularity_score=20),
    ]

    ranked, source = rank_candidates(
        products,
        [],
        current_product_id=CURRENT_ID,
        current_category_id=None,
        current_price_minor=None,
        exclude_ids={POPULAR_ID},
        weights=ScoringWeights(),
        now=NOW,
    )

    assert source == "popular"
    assert [item.product_id for item in ranked] == [COVIEW_ID]
    assert ranked[0].reason == "Popular right now"


def test_co_signals_only_pair_events_from_the_current_product_session() -> None:
    ranked, _ = rank_candidates(
        [candidate(COVIEW_ID)],
        [
            event("view", CURRENT_ID, "session-0000000001"),
            event("view", COVIEW_ID, "session-0000000002"),
        ],
        current_product_id=CURRENT_ID,
        current_category_id="different-category",
        current_price_minor=None,
        exclude_ids=set(),
        weights=ScoringWeights(co_view=1, co_purchase=0, category=0, price=0, recency=0),
        now=NOW,
    )

    assert ranked[0].reason == "Popular right now"
    assert ranked[0].score < 0.01


def test_old_activity_loses_recency_weight() -> None:
    old_event = HistoryEvent("view", "session-0000000001", COVIEW_ID, NOW.replace(month=9, day=1))
    ranked, _ = rank_candidates(
        [candidate(COVIEW_ID)],
        [old_event],
        current_product_id=None,
        current_category_id=None,
        current_price_minor=None,
        exclude_ids=set(),
        weights=ScoringWeights(co_view=0, co_purchase=0, category=0, price=0, recency=2),
        now=NOW,
    )

    assert ranked[0].score < 1.0
