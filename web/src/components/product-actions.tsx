"use client";

import { useEffect, useState } from "react";
import { sendStoreEvent } from "@/lib/events";
import { storeRequest } from "@/lib/store";
import type { Cart } from "@/lib/types";

export function ProductActions({ productId, stock }: { productId: string; stock: number }) {
  const [quantity, setQuantity] = useState(1);
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState("");

  useEffect(() => {
    sendStoreEvent({ type: "view", productId });
  }, [productId]);

  async function addToCart() {
    setPending(true);
    setMessage("");
    try {
      await storeRequest<Cart>("cart/items", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ productId, quantity }),
      });
      sendStoreEvent({ type: "add_to_cart", productId });
      window.dispatchEvent(new Event("store:cart-changed"));
      setMessage("Added to your cart.");
    } catch (error) {
      setMessage(error instanceof Error ? error.message : "Could not add this item.");
    } finally {
      setPending(false);
    }
  }

  return (
    <div className="space-y-3">
      <label className="grid max-w-32 gap-1 text-sm font-medium" htmlFor="product-quantity">
        Quantity
        <input
          id="product-quantity"
          type="number"
          min={1}
          max={Math.min(stock, 99)}
          value={quantity}
          onChange={(event) => {
            const next = Number(event.currentTarget.value);
            if (Number.isInteger(next)) setQuantity(Math.min(Math.max(next, 1), Math.min(stock, 99)));
          }}
          disabled={stock < 1 || pending}
          className="min-h-11 rounded-md border border-border bg-card px-3 focus-visible:outline-2 focus-visible:outline-ring"
        />
      </label>
      <button
        type="button"
        onClick={() => void addToCart()}
        disabled={stock < 1 || pending}
        className="min-h-12 w-full rounded-md bg-primary px-5 font-semibold text-primary-foreground transition-opacity hover:opacity-90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring disabled:cursor-not-allowed disabled:opacity-50 sm:w-auto"
      >
        {pending ? "Adding…" : stock < 1 ? "Sold out" : "Add to cart"}
      </button>
      <p aria-live="polite" className="min-h-6 text-sm text-muted-foreground">{message}</p>
    </div>
  );
}
