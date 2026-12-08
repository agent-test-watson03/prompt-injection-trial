import { randomUUID } from "node:crypto";
import { getSession, setSessionCookie } from "@/lib/session";

const eventsUrl = process.env.EVENTS_URL ?? "http://127.0.0.1:9000";
const acceptedTypes = new Set(["view", "search", "add_to_cart", "remove_from_cart"]);
const uuidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;

type EventInput = { id?: unknown; type?: unknown; productId?: unknown; query?: unknown };

export async function POST(request: Request): Promise<Response> {
  const origin = request.headers.get("origin");
  const fetchSite = request.headers.get("sec-fetch-site");
  const allowedOrigin = process.env.ALLOWED_ORIGIN ?? "http://localhost:3000";
  if ((origin && origin !== allowedOrigin) || (fetchSite && !["same-origin", "none"].includes(fetchSite))) {
    return Response.json({ title: "Request origin is not allowed" }, { status: 403 });
  }
  const body = await request.text();
  if (body.length > 4096) return Response.json({ title: "Event payload is too large" }, { status: 413 });

  let input: EventInput;
  try {
    input = JSON.parse(body) as EventInput;
  } catch {
    return Response.json({ title: "Event payload must be valid JSON" }, { status: 400 });
  }
  if (typeof input.id !== "string" || !uuidPattern.test(input.id)) {
    return Response.json({ title: "Event ID must be a UUID" }, { status: 400 });
  }
  if (typeof input.type !== "string" || !acceptedTypes.has(input.type)) {
    return Response.json({ title: "Unsupported event type" }, { status: 400 });
  }
  if (input.type === "search") {
    if (typeof input.query !== "string" || input.query.trim().length < 1 || input.query.length > 120) {
      return Response.json({ title: "Search events require a query up to 120 characters" }, { status: 400 });
    }
  } else if (typeof input.productId !== "string" || !uuidPattern.test(input.productId)) {
    return Response.json({ title: "Product events require a valid product ID" }, { status: 400 });
  }

  const session = getSession(request);
  const event = {
    id: input.id,
    type: input.type,
    sessionId: session.id,
    productId: typeof input.productId === "string" ? input.productId : null,
    query: typeof input.query === "string" ? input.query.trim() : null,
    occurredAt: new Date().toISOString(),
  };
  try {
    const upstream = await fetch(`${eventsUrl}/v1/events`, {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "X-Internal-Key": process.env.INTERNAL_SERVICE_KEY ?? "",
      },
      body: JSON.stringify(event),
      cache: "no-store",
      signal: AbortSignal.timeout(1500),
    });
    const headers = new Headers({
      "Cache-Control": "no-store",
      "Content-Type": "application/json",
    });
    if (session.isNew) setSessionCookie(headers, session.id);
    return new Response(await upstream.text(), { status: upstream.status, headers });
  } catch (error) {
    console.warn("Event intake is unavailable; storefront action continues", error);
    const headers = new Headers({ "Cache-Control": "no-store" });
    if (session.isNew) setSessionCookie(headers, session.id);
    return Response.json({ accepted: false }, { status: 202, headers });
  }
}
