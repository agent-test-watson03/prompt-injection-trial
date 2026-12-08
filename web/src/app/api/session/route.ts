import { getSession, setSessionCookie } from "@/lib/session";

export async function GET(request: Request): Promise<Response> {
  const session = getSession(request);
  const headers = new Headers({ "Cache-Control": "no-store" });
  if (session.isNew) setSessionCookie(headers, session.id);
  return Response.json({ sessionId: session.id }, { headers });
}
