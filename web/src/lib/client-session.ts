let readySession: Promise<void> | undefined;

export function ensureClientSession(): Promise<void> {
  if (!readySession) {
    readySession = fetch("/api/session", { cache: "no-store" }).then((response) => {
      if (!response.ok) throw new Error(`Session setup returned ${response.status}`);
    }).catch((error: unknown) => {
      readySession = undefined;
      console.warn("Could not initialize storefront session", error);
      throw error;
    });
  }
  return readySession;
}
