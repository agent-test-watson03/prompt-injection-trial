import { getSessionId } from "./session";

type EventType = "view" | "search" | "add_to_cart" | "remove_from_cart";

const eventsUrl = process.env.NEXT_PUBLIC_EVENTS_URL ?? "http://localhost:8081";

export async function recordEvent(
  type: EventType,
  productId: string,
): Promise<void> {
  if (!productId || typeof window === "undefined") {
    return;
  }

  try {
    const response = await fetch(`${eventsUrl}/api/events`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        eventId: window.crypto.randomUUID(),
        type,
        sessionId: getSessionId(),
        userId: null,
        productId,
        occurredAt: new Date().toISOString(),
      }),
      keepalive: true,
    });
    if (!response.ok && process.env.NODE_ENV === "development") {
      console.warn(`Optional event intake returned ${response.status}.`);
    }
  } catch {
    if (process.env.NODE_ENV === "development") {
      console.warn("Optional event intake is unavailable.");
    }
  }
}
