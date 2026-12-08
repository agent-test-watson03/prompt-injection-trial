import { getSession, setSessionCookie } from "@/lib/session";

const recommendationUrl = process.env.RECOMMENDER_URL ?? "http://127.0.0.1:8000";

export async function GET(request: Request): Promise<Response> {
  const session = getSession(request);
  const requestedUrl = new URL(request.url);
  const upstreamUrl = new URL(`${recommendationUrl}/v1/recommendations`);
  upstreamUrl.searchParams.set("sessionId", session.id);
  for (const key of ["currentProductId", "excludeIds"]) {
    const value = requestedUrl.searchParams.get(key);
    if (value) upstreamUrl.searchParams.set(key, value);
  }
  try {
    const upstream = await fetch(upstreamUrl, {
      headers: { "X-Internal-Key": process.env.INTERNAL_SERVICE_KEY ?? "" },
      cache: "no-store",
      signal: AbortSignal.timeout(1200),
    });
    const headers = new Headers({
      "Cache-Control": "no-store",
      "Content-Type": "application/json",
    });
    if (session.isNew) setSessionCookie(headers, session.id);
    return new Response(await upstream.text(), { status: upstream.status, headers });
  } catch (error) {
    console.warn("Recommendation service is unavailable", error);
    return Response.json(
      { title: "Recommendations are temporarily unavailable" },
      { status: 503, headers: { "Cache-Control": "no-store" } },
    );
  }
}
