import json
from pathlib import Path

from jsonschema import Draft202012Validator

CONTRACTS = Path(__file__).resolve().parents[2] / "contracts" / "schemas"


def test_event_schema_accepts_public_and_internal_events():
    schema = json.loads((CONTRACTS / "event.schema.json").read_text())
    validator = Draft202012Validator(schema)
    base = {
        "eventId": "123e4567-e89b-12d3-a456-426614174001",
        "eventType": "view",
        "sessionId": "session-123",
        "userId": None,
        "productId": "sku-001",
        "occurredAt": "2025-01-01T12:00:00Z",
    }
    assert validator.is_valid(base)
    assert validator.is_valid({**base, "eventType": "purchase"})
    assert not validator.is_valid({**base, "eventType": "delete"})
    assert not validator.is_valid({**base, "extra": "not allowed"})


def test_recommendation_schema_bounds_response_request():
    schema = json.loads((CONTRACTS / "recommendations.schema.json").read_text())
    payload = {
        "sessionId": "session-123",
        "userId": None,
        "currentProductId": "sku-001",
        "cartProductIds": [],
        "products": [{"id": "sku-001", "categoryId": "audio", "priceCents": 100, "stock": 2}],
        "limit": 8,
    }
    assert Draft202012Validator(schema).is_valid(payload)
    assert not Draft202012Validator(schema).is_valid({**payload, "limit": 9})
