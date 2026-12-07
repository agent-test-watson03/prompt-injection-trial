"use client";

import Image from "next/image";
import Link from "next/link";
import { useEffect, useState } from "react";
import { getImageUrl } from "@/lib/api";
import { getSessionId } from "@/lib/session";
import { formatMoney } from "@/lib/format";
import type { Recommendation } from "@/lib/types";

const recommenderUrl =
  process.env.NEXT_PUBLIC_RECOMMENDER_URL ?? "http://localhost:8000";

export function RecommendationRail({
  title = "Recommended for you",
  currentProductId,
  categoryId,
  excludeIds = [],
}: {
  title?: string;
  currentProductId?: string;
  categoryId?: string;
  excludeIds?: string[];
}) {
  const [items, setItems] = useState<Recommendation[]>([]);
  const [loading, setLoading] = useState(true);
  const [unavailable, setUnavailable] = useState(false);

  useEffect(() => {
    const sessionId = getSessionId();
    if (!sessionId) return;
    let active = true;
    let hasItems = false;
    const params = new URLSearchParams({ session_id: sessionId });
    if (currentProductId) params.set("current_product_id", currentProductId);
    if (categoryId) params.set("category_id", categoryId);
    for (const id of excludeIds) params.append("exclude_id", id);

    void fetch(`${recommenderUrl}/recommendations?${params}`, {
      credentials: "include",
      cache: "no-store",
    })
      .then(async (response) => {
        if (!response.ok)
          throw new Error("Recommendations are temporarily unavailable.");
        return (await response.json()) as { items: Recommendation[] };
      })
      .then((data) => {
        if (!active) return;
        setItems(data.items.slice(0, 8));
        hasItems = data.items.length > 0;
        setUnavailable(false);
      })
      .catch(() => {
        if (active) setUnavailable(true);
      })
      .finally(() => {
        if (active) setLoading(false);
      });

    const source = new EventSource(
      `${recommenderUrl}/recommendations/stream?${params}`,
      { withCredentials: true },
    );
    source.addEventListener("recommendations", (event) => {
      if (!active) return;
      try {
        const data = JSON.parse((event as MessageEvent<string>).data) as {
          items: Recommendation[];
        };
        setItems(data.items.slice(0, 8));
        hasItems = data.items.length > 0;
        setUnavailable(false);
        setLoading(false);
      } catch {
        setUnavailable(true);
      }
    });
    source.addEventListener("unavailable", () => {
      if (active && !hasItems) setUnavailable(true);
    });
    source.onerror = () => {
      if (active && !hasItems) setUnavailable(true);
    };

    return () => {
      active = false;
      source.close();
    };
  }, [categoryId, currentProductId, excludeIds]);

  return (
    <section
      className="section recommendation"
      aria-labelledby="recommendation-title"
    >
      <div className="section-heading">
        <div>
          <p className="eyebrow">Picked for your next find</p>
          <h2 id="recommendation-title">{title}</h2>
        </div>
      </div>
      {loading && items.length === 0 ? (
        <div className="loading-grid" aria-label="Loading recommendations">
          <div className="skeleton skeleton-card" />
          <div className="skeleton skeleton-card" />
          <div className="skeleton skeleton-card" />
          <div className="skeleton skeleton-card" />
        </div>
      ) : items.length > 0 ? (
        <div className="product-grid">
          {items.map((item) => (
            <article className="product-card" key={item.product.id}>
              <Link href={`/products/${item.product.id}`}>
                <div className="product-image-wrap">
                  <Image
                    className="product-image"
                    src={getImageUrl(item.product.imageUrl)}
                    alt={item.product.name}
                    width={640}
                    height={480}
                    unoptimized
                    onError={(event) => {
                      event.currentTarget.src = "/placeholder-product.svg";
                    }}
                  />
                </div>
                <div className="product-copy">
                  <p className="product-category">{item.product.category}</p>
                  <span className="product-name">{item.product.name}</span>
                  <div className="product-card-footer">
                    <span className="price">
                      {formatMoney(item.product.priceMinor)}
                    </span>
                    <span className="stock-pill">In stock</span>
                  </div>
                  <span className="reason-pill">{item.reason}</span>
                </div>
              </Link>
            </article>
          ))}
        </div>
      ) : (
        <div className="notice-box" role={unavailable ? "status" : "status"}>
          {unavailable
            ? "Personalized suggestions are temporarily unavailable. You can keep browsing and shopping."
            : "Your picks are being prepared. Check back after exploring a few items."}
        </div>
      )}
    </section>
  );
}
