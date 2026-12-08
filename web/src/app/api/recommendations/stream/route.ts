import { getSession, setSessionCookie } from "@/lib/session";

const eventsUrl = process.env.EVENTS_URL ?? "http://127.0.0.1:9000";

export async function GET(request: Request): Promise<Response> {
  const session = getSession(request);
  const upstreamUrl = new URL(`${eventsUrl}/v1/events/stream`);
  upstreamUrl.searchParams.set("sessionId", session.id);
  const headers = new Headers({
    Accept: "text/event-stream",
    "X-Internal-Key": process.env.INTERNAL_SERVICE_KEY ?? "",
  });

  try {
    const upstream = await fetch(upstreamUrl, {
      headers,
      cache: "no-store",
      signal: request.signal,
    });
    const responseHeaders = new Headers({
      "Cache-Control": "no-cache, no-transform",
      Connection: "keep-alive",
      "Content-Type": "text/event-stream",
      "X-Accel-Buffering": "no",
    });
    if (session.isNew) setSessionCookie(responseHeaders, session.id);
    return new Response(upstream.body, { status: upstream.status, headers: responseHeaders });
  } catch (error) {
    console.warn("Live recommendation stream is unavailable", error);
    return Response.json(
      { title: "Live suggestions are temporarily unavailable" },
      { status: 503, headers: { "Cache-Control": "no-store" } },
    );
  }
}
