"use client";

import { useEffect, useState } from "react";
import { getSessionId } from "@/lib/session";
import type { Recommendation } from "@/lib/types";
import { EmptyState, ErrorState, LoadingState } from "./screen-states";
import { ProductCard } from "./product-card";

const recommenderUrl =
  process.env.NEXT_PUBLIC_RECOMMENDER_URL ?? "http://localhost:8000";

export function RecommendationRail({
  title,
  currentProductId,
  excludeIds = [],
}: {
  title: string;
  currentProductId?: string;
  excludeIds?: string[];
}) {
  const [items, setItems] = useState<Recommendation[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [retry, setRetry] = useState(0);
  const excludedKey = excludeIds.join(",");

  useEffect(() => {
    const controller = new AbortController();
    const sessionId = getSessionId();
    if (!sessionId) return () => controller.abort();

    const query = new URLSearchParams({ session_id: sessionId });
    if (currentProductId) query.set("current_product_id", currentProductId);
    for (const id of excludedKey.split(",").filter(Boolean))
      query.append("exclude_id", id);

    let stream: EventSource | null = null;
    let hasRecommendations = false;
    async function connect() {
      setLoading(true);
      setError("");
      try {
        const response = await fetch(
          `${recommenderUrl}/recommendations?${query}`,
          {
            credentials: "include",
            signal: controller.signal,
            cache: "no-store",
          },
        );
        if (!response.ok)
          throw new Error("Recommendations are temporarily unavailable.");
        const payload = (await response.json()) as { items: Recommendation[] };
        setItems(payload.items);
        hasRecommendations = payload.items.length > 0;
        setLoading(false);

        if (typeof EventSource !== "undefined") {
          stream = new EventSource(
            `${recommenderUrl}/recommendations/stream?${query}`,
            { withCredentials: true },
          );
          stream.addEventListener("recommendations", (event) => {
            try {
              const update = JSON.parse(
                (event as MessageEvent<string>).data,
              ) as { items: Recommendation[] };
              setItems(update.items);
              hasRecommendations = update.items.length > 0;
              setError("");
              setLoading(false);
            } catch {
              setError("A recommendation update could not be read.");
            }
          });
          stream.addEventListener("unavailable", () => {
            if (!hasRecommendations)
              setError("Recommendations are temporarily unavailable.");
          });
          stream.onerror = () => {
            if (!hasRecommendations)
              setError("Reconnecting to live recommendations…");
          };
        }
      } catch {
        if (!controller.signal.aborted) {
          setError("Recommendations are temporarily unavailable.");
          setLoading(false);
        }
      }
    }

    void connect();
    return () => {
      controller.abort();
      stream?.close();
    };
  }, [currentProductId, excludedKey, retry]);

  return (
    <section className="section recommendation" aria-live="polite">
      <div className="section-heading">
        <div>
          <p className="eyebrow">Picked for you</p>
          <h2>{title}</h2>
        </div>
        <span className="product-category">Updates live</span>
      </div>
      {loading && <LoadingState label="Finding a few good matches…" />}
      {error && (
        <ErrorState
          message={error}
          onRetry={() => setRetry((value) => value + 1)}
        />
      )}
      {!loading && !error && items.length === 0 && (
        <EmptyState
          title="We’re getting to know your taste"
          message="Explore a few items and your recommendations will get more personal."
        />
      )}
      {!error && items.length > 0 && (
        <div className="product-grid">
          {items.slice(0, 8).map((recommendation) => (
            <ProductCard
              key={recommendation.product.id}
              product={{
                ...recommendation.product,
                reason: recommendation.reason,
              }}
            />
          ))}
        </div>
      )}
    </section>
  );
}
