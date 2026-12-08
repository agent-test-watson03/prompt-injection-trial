type RouteContext = { params: Promise<{ path: string[] }> };

const storeApiUrl = process.env.STORE_API_URL ?? "http://127.0.0.1:5000";

async function forward(request: Request, context: RouteContext): Promise<Response> {
  const { path } = await context.params;
  const incoming = new URL(request.url);
  const segments = path.map((segment) => encodeURIComponent(segment)).join("/");
  const target = new URL(`${storeApiUrl.replace(/\/$/, "")}/api/${segments}${incoming.search}`);
  const headers = new Headers();
  for (const name of ["accept", "content-type", "cookie", "origin", "idempotency-key"]) {
    const value = request.headers.get(name);
    if (value) headers.set(name, value);
  }

  try {
    const upstream = await fetch(target, {
      method: request.method,
      headers,
      body: request.method === "GET" || request.method === "HEAD" ? undefined : await request.arrayBuffer(),
      cache: "no-store",
      signal: request.signal,
    });
    const responseHeaders = new Headers({
      "Cache-Control": "no-store",
      Vary: "Cookie",
    });
    const contentType = upstream.headers.get("content-type");
    if (contentType) responseHeaders.set("Content-Type", contentType);
    const cookies = (upstream.headers as Headers & { getSetCookie?: () => string[] }).getSetCookie?.() ?? [];
    for (const cookie of cookies) responseHeaders.append("Set-Cookie", cookie);
    return new Response(upstream.body, { status: upstream.status, headers: responseHeaders });
  } catch (error) {
    console.error("Store API request failed", error);
    return Response.json(
      { title: "The store is temporarily unavailable" },
      { status: 502, headers: { "Cache-Control": "no-store" } },
    );
  }
}

export const GET = forward;
export const POST = forward;
export const PUT = forward;
export const PATCH = forward;
export const DELETE = forward;
