import json
import os
import time
import urllib.error
import urllib.request
import uuid

BASE = os.getenv("EVENTS_URL", "http://127.0.0.1:9000")
ACTIONS = ("view", "view", "search", "add_to_cart", "view", "remove_from_cart")


def main():
    for shopper in range(16):
        session = f"seed-shopper-{shopper:02d}"
        for step in range(6):
            product_number = ((shopper * 13 + step * 7) % 200) + 1
            body = json.dumps({
                "eventId": str(uuid.uuid5(uuid.NAMESPACE_URL, f"smart-store-seed:{session}:{step}")),
                "eventType": ACTIONS[step],
                "sessionId": session,
                "userId": None,
                "productId": f"sku-{product_number:03d}",
                "occurredAt": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
            }).encode()
            request = urllib.request.Request(BASE + "/events", body, {"Content-Type": "application/json"}, method="POST")
            try:
                with urllib.request.urlopen(request, timeout=3) as response:
                    if response.status != 202:
                        raise RuntimeError(f"event seed rejected ({response.status})")
            except urllib.error.HTTPError as error:
                if error.code != 409:
                    raise
    print("Seeded simulated browsing, search, cart and view history.")


if __name__ == "__main__":
    main()
