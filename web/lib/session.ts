"use client";

const sessionStorageKey = "smart-store-session";

export function getSessionId(): string {
  if (typeof window === "undefined") {
    return "";
  }

  const existing = window.sessionStorage.getItem(sessionStorageKey);
  if (existing) {
    return existing;
  }

  const sessionId = window.crypto.randomUUID();
  window.sessionStorage.setItem(sessionStorageKey, sessionId);
  return sessionId;
}
