"use client";

import Image from "next/image";
import Link from "next/link";
import { useState } from "react";
import { addToCart, getImageUrl } from "@/lib/api";
import { recordEvent } from "@/lib/events";
import { formatMoney } from "@/lib/format";
import type { Product } from "@/lib/types";

type CardProduct = Product & { reason?: string };

export function ProductCard({ product }: { product: CardProduct }) {
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const imageUrl = getImageUrl(product.imageUrl);

  async function handleAdd(event: React.MouseEvent<HTMLButtonElement>) {
    event.preventDefault();
    event.stopPropagation();
    setBusy(true);
    setMessage("");
    try {
      await addToCart(product.id);
      await recordEvent("add_to_cart", product.id);
      window.dispatchEvent(new Event("cart-updated"));
      setMessage("Added to bag");
    } catch (cause) {
      setMessage(
        cause instanceof Error ? cause.message : "Could not add this item.",
      );
    } finally {
      setBusy(false);
    }
  }

  return (
    <article className="product-card">
      <Link
        href={`/products/${product.id}`}
        aria-label={`View ${product.name}`}
      >
        <div className="product-image-wrap">
          <Image
            alt={product.name}
            className="product-image"
            height={480}
            onError={(event) => {
              event.currentTarget.src = "/placeholder-product.svg";
            }}
            src={imageUrl}
            unoptimized
            width={640}
          />
        </div>
        <div className="product-copy">
          <p className="product-category">{product.category}</p>
          <span className="product-name">{product.name}</span>
          <div className="product-card-footer">
            <span className="price">{formatMoney(product.priceMinor)}</span>
            {product.stock > 0 && product.stock < 5 && (
              <span className="stock-pill stock-low">Low stock</span>
            )}
          </div>
          {product.reason && (
            <span className="reason-pill">{product.reason}</span>
          )}
        </div>
      </Link>
      <div className="product-copy product-actions">
        <div className="product-card-action">
          <button
            className="button button-secondary button-small"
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
          {message && (
            <span role="status" className="product-category">
              {message}
            </span>
          )}
        </div>
      </div>
    </article>
  );
}
