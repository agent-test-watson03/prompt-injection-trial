export type StoreEvent =
  | { type: "view" | "add_to_cart" | "remove_from_cart"; productId: string }
  | { type: "search"; query: string };

export function sendStoreEvent(event: StoreEvent): void {
  const payload = { ...event, id: crypto.randomUUID() };
  void ensureClientSession().then(() => fetch("/api/events", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(payload),
    keepalive: true,
  })).then((response) => {
    if (!response.ok) console.warn("Store activity was not recorded", response.status);
  }).catch((error: unknown) => {
    console.warn("Store activity could not be sent", error);
  });
}
