import importlib
import json
import os
from pathlib import Path

from fastapi.testclient import TestClient

import recommender.main as recommender_main


SERVICE_KEY = os.environ.get("INTERNAL_SERVICE_KEY", "")
SESSION_ID = "recommendation-test-session-0001"


def test_recommendations_fall_back_to_popular_when_redis_is_unavailable(monkeypatch) -> None:
    assert len(SERVICE_KEY) >= 32, "tests require the configured internal service key"
    monkeypatch.setenv("REDIS_URL", "redis://127.0.0.1:1/0")
    monkeypatch.setenv("INTERNAL_SERVICE_KEY", SERVICE_KEY)
    module = importlib.reload(recommender_main)
    try:
        with TestClient(module.app) as client:
            health = client.get("/health")
            assert health.status_code == 200
            assert health.json()["redis"] == "degraded"

            response = client.get(
                "/v1/recommendations",
                params={"sessionId": SESSION_ID},
                headers={"X-Internal-Key": SERVICE_KEY},
            )

        assert response.status_code == 200
        payload = response.json()
        assert payload["source"] == "popular"
        assert 1 <= len(payload["items"]) <= 8
        assert all(item["stock"] > 0 for item in payload["items"])
        assert all(item["reason"] == "Popular right now" for item in payload["items"])

        schema_path = Path(__file__).resolve().parents[1] / "contracts/schemas/recommendations.schema.json"
        schema = json.loads(schema_path.read_text(encoding="utf-8"))
        from jsonschema import validate

        validate(payload, schema)
    finally:
        importlib.reload(recommender_main)


def test_recommendations_reject_an_invalid_internal_key() -> None:
    with TestClient(recommender_main.app) as client:
        response = client.get(
            "/v1/recommendations",
            params={"sessionId": SESSION_ID},
            headers={"X-Internal-Key": "incorrect"},
        )
    assert response.status_code == 403


def test_recommendations_reject_invalid_session_before_calling_store_api() -> None:
    with TestClient(recommender_main.app) as client:
        response = client.get(
            "/v1/recommendations",
            params={"sessionId": "bad"},
            headers={"X-Internal-Key": SERVICE_KEY},
        )
    assert response.status_code == 422
