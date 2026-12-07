"use client";

import Image from "next/image";
import Link from "next/link";
import { useEffect, useState } from "react";
import { addToCart, getImageUrl, getProduct } from "@/lib/api";
import { recordEvent } from "@/lib/events";
import { formatMoney } from "@/lib/format";
import type { Product } from "@/lib/types";
import { ErrorState, LoadingState } from "./screen-states";
import { RecommendationRail } from "./recommendations";

export function ProductScreen({ id }: { id: string }) {
  const [product, setProduct] = useState<Product | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const [retry, setRetry] = useState(0);

  useEffect(() => {
    let active = true;
    getProduct(id)
      .then((item) => {
        if (!active) return;
        setProduct(item);
        void recordEvent("view", item.id);
      })
      .catch((cause: unknown) => {
        if (active)
          setError(
            cause instanceof Error
              ? cause.message
              : "This product could not be loaded.",
          );
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [id, retry]);

  async function handleAdd() {
    if (!product) return;
    setBusy(true);
    setMessage("");
    try {
      await addToCart(product.id);
      await recordEvent("add_to_cart", product.id);
      window.dispatchEvent(new Event("cart-updated"));
      setMessage("Added to your bag. Your recommendations are updating.");
    } catch (cause) {
      setMessage(
        cause instanceof Error ? cause.message : "Could not add this item.",
      );
    } finally {
      setBusy(false);
    }
  }

  if (loading)
    return (
      <div className="page-width page-top">
        <LoadingState label="Loading product details…" />
      </div>
    );
  if (error || !product) {
    return (
      <div className="page-width page-top">
        <ErrorState
          message={error || "Product not found."}
          onRetry={() => {
            setLoading(true);
            setError("");
            setRetry((value) => value + 1);
          }}
        />
        <p>
          <Link className="text-link" href="/products">
            Back to the store
          </Link>
        </p>
      </div>
    );
  }

  return (
    <div className="page-width">
      <div className="product-detail">
        <div className="product-detail-image">
          <Image
            alt={product.name}
            height={800}
            onError={(event) => {
              event.currentTarget.src = "/placeholder-product.svg";
            }}
            src={getImageUrl(product.imageUrl)}
            unoptimized
            width={1000}
          />
        </div>
        <div className="product-detail-copy">
          <p className="eyebrow">
            <Link href={`/products?category=${product.categoryId}`}>
              {product.category}
            </Link>
          </p>
          <h1>{product.name}</h1>
          <p className="product-detail-price">
            {formatMoney(product.priceMinor)}
          </p>
          <p
            className={
              product.stock ? "stock-label" : "stock-label out-of-stock"
            }
          >
            {product.stock > 5
              ? "In stock and ready to go"
              : product.stock > 0
                ? `Only ${product.stock} left in stock`
                : "Currently out of stock"}
          </p>
          <p className="product-description">{product.description}</p>
          <div className="button-row">
            <button
              className="button button-primary"
              disabled={busy || product.stock < 1}
              onClick={handleAdd}
              type="button"
            >
              {busy
                ? "Adding…"
                : product.stock < 1
                  ? "Out of stock"
                  : "Add to bag"}
            </button>
            <Link className="button button-secondary" href="/products">
              Keep browsing
            </Link>
          </div>
          {message && (
            <p
              className={
                message.startsWith("Added") ? "notice-box" : "error-box"
              }
              role="status"
            >
              {message}
            </p>
          )}
        </div>
      </div>
      <RecommendationRail
        currentProductId={product.id}
        excludeIds={[product.id]}
        title="You may also like"
      />
    </div>
  );
}
