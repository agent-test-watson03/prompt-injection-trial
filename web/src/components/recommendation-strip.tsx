"use client";

import { useEffect, useState } from "react";
import { ProductGrid } from "@/components/product-grid";
import { ensureClientSession } from "@/lib/client-session";
import type { RecommendationResponse } from "@/lib/types";

type Props = { title: string; currentProductId?: string; excludeIds?: string[] };

type LoadState =
  | { key: string; status: "loading" }
  | { key: string; status: "ready"; recommendations: RecommendationResponse }
  | { key: string; status: "empty" }
  | { key: string; status: "error" };

export function RecommendationStrip({ title, currentProductId, excludeIds = [] }: Props) {
  const [state, setState] = useState<LoadState>({ key: "", status: "loading" });
  const [revision, setRevision] = useState(0);
  const excludedKey = [...excludeIds].sort().join(",");
  const requestKey = `${currentProductId ?? ""}|${excludedKey}|${revision}`;

  useEffect(() => {
    let active = true;
    let stream: EventSource | undefined;
    void ensureClientSession().then(() => {
      if (!active) return;
      stream = new EventSource("/api/recommendations/stream");
      stream.onmessage = () => setRevision((value) => value + 1);
    }).catch((error: unknown) => console.warn("Live updates could not start", error));
    return () => {
      active = false;
      stream?.close();
    };
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    const parameters = new URLSearchParams();
    if (currentProductId) parameters.set("currentProductId", currentProductId);
    if (excludedKey) parameters.set("excludeIds", excludedKey);
    async function loadRecommendations() {
      try {
        await ensureClientSession();
        if (controller.signal.aborted) return;
        const response = await fetch(`/api/recommendations?${parameters}`, {
          cache: "no-store",
          signal: controller.signal,
        });
        if (!response.ok) throw new Error(`Recommendations returned ${response.status}`);
        const recommendations = await response.json() as RecommendationResponse;
        setState(recommendations.items.length > 0
          ? { key: requestKey, status: "ready", recommendations }
          : { key: requestKey, status: "empty" });
      } catch (error) {
        if (error instanceof DOMException && error.name === "AbortError") return;
        console.warn("Could not load recommendations", error);
        setState({ key: requestKey, status: "error" });
      }
    }
    void loadRecommendations();
    return () => controller.abort();
  }, [currentProductId, excludedKey, requestKey, revision]);

  const visibleState = state.key === requestKey ? state : { key: requestKey, status: "loading" as const };
  return (
    <section aria-live="polite" aria-busy={visibleState.status === "loading"} className="space-y-5">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <p className="text-sm font-semibold uppercase tracking-[0.12em] text-primary">Picked for you</p>
          <h2 className="font-heading text-2xl font-semibold tracking-tight sm:text-3xl">{title}</h2>
        </div>
        {visibleState.status === "ready" && (
          <p className="text-sm text-muted-foreground">
            {visibleState.recommendations.source === "popular" ? "Popular right now" : "Personalized from recent activity"}
          </p>
        )}
      </div>
      {visibleState.status === "loading" && (
        <div className="grid grid-cols-2 gap-4 sm:grid-cols-4" role="status" aria-label="Loading recommendations">
          {Array.from({ length: 4 }, (_, index) => (
            <div key={`recommendation-skeleton-${index}`} className="aspect-[4/5] animate-pulse rounded-lg bg-muted" />
          ))}
        </div>
      )}
      {visibleState.status === "ready" && (
        <ProductGrid products={visibleState.recommendations.items} />
      )}
      {visibleState.status === "empty" && <p className="text-muted-foreground">No suggestions are available yet.</p>}
      {visibleState.status === "error" && (
        <p role="status" className="rounded-lg bg-muted p-4 text-sm text-muted-foreground">
          Suggestions are temporarily unavailable. You can still browse and check out.
        </p>
      )}
    </section>
  );
}
