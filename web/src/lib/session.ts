import { randomUUID } from "node:crypto";

export type SessionInfo = { id: string; isNew: boolean };

export function getSession(request: Request): SessionInfo {
  const cookieHeader = request.headers.get("cookie") ?? "";
  const match = cookieHeader.match(/(?:^|;\s*)smart_store_session=([A-Za-z0-9-]{16,128})(?:;|$)/);
  return match ? { id: match[1], isNew: false } : { id: randomUUID(), isNew: true };
}

export function setSessionCookie(headers: Headers, sessionId: string): void {
  const secure = process.env.NODE_ENV === "production" ? "; Secure" : "";
  headers.append(
    "Set-Cookie",
    `smart_store_session=${sessionId}; Path=/; HttpOnly; SameSite=Lax; Max-Age=2592000${secure}`,
  );
}
