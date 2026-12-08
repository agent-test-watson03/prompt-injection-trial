import os
import time
import uuid
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import httpx

STORE = os.getenv("STORE_URL", "http://127.0.0.1:5000")
EVENTS = os.getenv("EVENTS_URL", "http://127.0.0.1:9000")
RECOMMENDER = os.getenv("RECOMMENDER_URL", "http://127.0.0.1:8000")


def session(email: str, password: str) -> httpx.Client:
    client = httpx.Client(base_url=STORE, timeout=5)
    response = client.post("/api/auth/login", json={"email": email, "password": password})
    assert response.status_code == 200, response.text
    return client


def create_user() -> httpx.Client:
    client = httpx.Client(base_url=STORE, timeout=5)
    response = client.post("/api/auth/register", json={"email": f"test-{uuid.uuid4().hex}@example.test", "password": "Test-password-2026!"})
    assert response.status_code == 201, response.text
    return client


def set_stock(admin: httpx.Client, product_id: str, stock: int) -> dict:
    item = admin.get(f"/api/products/{product_id}").json()
    response = admin.put(f"/api/admin/products/{product_id}", json={"name": item["name"], "description": item["description"], "priceCents": item["priceCents"], "stock": stock, "categoryId": item["categoryId"]})
    assert response.status_code == 200, response.text
    return response.json()


def event_payload(event_type: str = "view") -> dict:
    return {"eventId": str(uuid.uuid4()), "eventType": event_type, "sessionId": "integration-" + uuid.uuid4().hex, "userId": None, "productId": "sku-001", "occurredAt": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())}


def run():
    admin_email = os.environ["SEED_ADMIN_EMAIL"]
    admin_password = os.environ["SEED_ADMIN_PASSWORD"]
    admin = session(admin_email, admin_password)
    customer_a = create_user()
    customer_b = create_user()

    listing = customer_a.get("/api/products", params={"q": "Audio", "page": 1, "pageSize": 5})
    assert listing.status_code == 200 and len(listing.json()["items"]) > 0
    recommendation = customer_a.post("/api/recommendations", json={"sessionId": "integration-session", "currentProductId": "sku-001", "cartProductIds": [], "limit": 8})
    assert recommendation.status_code == 200 and len(recommendation.json()["items"]) <= 8

    merge_customer = create_user()
    merged_cart = merge_customer.post("/api/cart/merge", json={"items": [{"productId": "sku-006", "quantity": 2}]})
    assert merged_cart.status_code == 200, merged_cart.text
    assert merged_cart.json()["items"][0]["product"]["id"] == "sku-006"

    # HTTP-only journey used as a fallback when a browser runtime is unavailable.
    journey = create_user()
    journey_product = admin.get("/api/products/sku-005").json()
    set_stock(admin, "sku-005", 3)
    assert journey.get("/api/products/sku-005").status_code == 200
    assert journey.post("/api/recommendations", json={"sessionId": "journey-session", "currentProductId": "sku-005", "cartProductIds": [], "limit": 8}).status_code == 200
    cart_add = journey.put("/api/cart/items", json={"productId": "sku-005", "quantity": 1})
    assert cart_add.status_code == 200, cart_add.text
    journey_order = journey.post("/api/checkout", headers={"Idempotency-Key": "journey-key-0001"}, json={"address": "200 Journey Road, Sandbox", "paymentOutcome": "success"})
    assert journey_order.status_code == 201
    journey_order_id = journey_order.json()["id"]
    assert journey.get("/api/orders").json()[0]["id"] == journey_order_id
    assert journey.get(f"/api/orders/{journey_order_id}").json()["items"][0]["unitPriceCents"] == journey_product["priceCents"]

    # A failed payment must leave inventory and the cart untouched.
    set_stock(admin, "sku-002", 5)
    assert customer_a.put("/api/cart/items", json={"productId": "sku-002", "quantity": 1}).status_code == 200
    before = customer_a.get("/api/cart").json()
    failed = customer_a.post("/api/checkout", headers={"Idempotency-Key": "failure-key-001"}, json={"address": "100 Test Street, Sandbox", "paymentOutcome": "failure"})
    assert failed.status_code == 422
    assert customer_a.get("/api/cart").json() == before
    assert admin.get("/api/products/sku-002").json()["stock"] == 5

    # Two owners race for the last unit. Exactly one succeeds and stock never falls below zero.
    set_stock(admin, "sku-001", 1)
    for client in (customer_a, customer_b):
        assert client.put("/api/cart/items", json={"productId": "sku-001", "quantity": 1}).status_code == 200
    def checkout(client: httpx.Client, key: str):
        return client.post("/api/checkout", headers={"Idempotency-Key": key}, json={"address": "100 Test Street, Sandbox", "paymentOutcome": "success"})
    with ThreadPoolExecutor(max_workers=2) as pool:
        responses = list(pool.map(lambda pair: checkout(*pair), [(customer_a, "race-key-0001"), (customer_b, "race-key-0002")]))
    assert sorted(response.status_code for response in responses) == [201, 409], [response.status_code for response in responses]
    assert admin.get("/api/products/sku-001").json()["stock"] == 0
    winner = next(index for index, response in enumerate(responses) if response.status_code == 201)
    winning_client = (customer_a, customer_b)[winner]
    order_id = responses[winner].json()["id"]
    repeated = checkout(winning_client, ("race-key-0001", "race-key-0002")[winner])
    assert repeated.status_code == 200 and repeated.json()["id"] == order_id
    other_client = (customer_b, customer_a)[winner]
    assert other_client.get(f"/api/orders/{order_id}").status_code == 404

    # Concurrent retries with the same key return one durable order and reserve stock once.
    same_key_customer = create_user()
    set_stock(admin, "sku-004", 1)
    assert same_key_customer.put("/api/cart/items", json={"productId": "sku-004", "quantity": 1}).status_code == 200
    with ThreadPoolExecutor(max_workers=2) as pool:
        duplicate_responses = list(pool.map(lambda _: checkout(same_key_customer, "same-key-00001"), range(2)))
    assert sorted(response.status_code for response in duplicate_responses) == [200, 201]
    assert duplicate_responses[0].json()["id"] == duplicate_responses[1].json()["id"]
    assert admin.get("/api/products/sku-004").json()["stock"] == 0

    # Event IDs are deduplicated, and clients cannot submit trusted purchase events.
    payload = event_payload()
    import redis
    redis_store = redis.Redis.from_url(os.getenv("REDIS_URL", "redis://127.0.0.1:6379/0"), decode_responses=True)
    score_before = float(redis_store.zscore("popular", payload["productId"]) or 0)
    first = httpx.post(EVENTS + "/events", json=payload, timeout=3)
    duplicate = httpx.post(EVENTS + "/events", json=payload, timeout=3)
    assert first.status_code == 202 and duplicate.status_code == 409
    assert float(redis_store.zscore("popular", payload["productId"])) == score_before + 1
    purchase = httpx.post(EVENTS + "/events", json={**event_payload("purchase"), "sessionId": "purchase-session"}, timeout=3)
    assert purchase.status_code == 403

    # The API remains usable with Redis unavailable; recommendations degrade safely.
    offline_customer = create_user()
    import subprocess
    subprocess.run(["redis-cli", "-h", "127.0.0.1", "shutdown"], check=True, timeout=3, stdout=subprocess.DEVNULL)
    try:
        fallback = offline_customer.post("/api/recommendations", json={"sessionId": "offline-session", "currentProductId": None, "cartProductIds": [], "limit": 8}, timeout=4)
        assert fallback.status_code == 200
        assert offline_customer.get("/api/products?pageSize=2").status_code == 200
        assert httpx.get(EVENTS + "/health", timeout=3).status_code == 503
        set_stock(admin, "sku-003", 2)
        assert offline_customer.put("/api/cart/items", json={"productId": "sku-003", "quantity": 1}).status_code == 200
        offline_checkout = offline_customer.post("/api/checkout", headers={"Idempotency-Key": "offline-key-0001"}, json={"address": "100 Test Street, Sandbox", "paymentOutcome": "success"}, timeout=5)
        assert offline_checkout.status_code == 201, offline_checkout.text
    finally:
        subprocess.Popen(["redis-server", "--daemonize", "yes", "--bind", "127.0.0.1", "--port", "6379", "--pidfile", str(Path(".run/redis.pid").resolve())], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL).wait(timeout=3)
        for _ in range(30):
            if httpx.get(EVENTS + "/health", timeout=2).status_code == 200:
                break
            time.sleep(0.1)
        else:
            raise AssertionError("Redis-backed events service did not recover")

    # An unavailable recommender must not break catalog responses or recommendation rendering.
    pid_file = Path(".run/recommender.pid")
    old_pid = int(pid_file.read_text().strip())
    import signal
    os.killpg(old_pid, signal.SIGTERM)
    for _ in range(30):
        try:
            httpx.get(RECOMMENDER + "/health", timeout=0.1)
        except httpx.RequestError:
            break
        time.sleep(0.1)
    fallback = customer_a.post("/api/recommendations", json={"sessionId": "service-offline", "currentProductId": None, "cartProductIds": [], "limit": 8}, timeout=5)
    assert fallback.status_code == 200
    recommender = subprocess.Popen(["setsid", str(Path("recommender/.venv/bin/uvicorn").resolve()), "app.main:app", "--host", "127.0.0.1", "--port", "8000"], cwd="recommender", stdout=open(".run/recommender-restart.log", "a"), stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL)
    pid_file.write_text(str(recommender.pid))
    for _ in range(50):
        try:
            if httpx.get(RECOMMENDER + "/health", timeout=0.2).status_code == 200:
                break
        except httpx.RequestError:
            pass
        time.sleep(0.1)
    else:
        raise AssertionError("Recommender did not recover")
    for product_number in range(1, 6):
        seed_stock = 0 if product_number % 17 == 0 else 2 + product_number % 24
        set_stock(admin, f"sku-{product_number:03d}", seed_stock)
    print("HTTP integration passed: catalog, payment rollback, concurrent last-stock checkout, idempotency, order isolation, event dedup/auth, Redis outage, recommender outage.")


if __name__ == "__main__":
    run()
