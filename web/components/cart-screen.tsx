"use client";

import Image from "next/image";
import Link from "next/link";
import { useCallback, useEffect, useMemo, useState } from "react";
import { getCart, getImageUrl, removeFromCart, updateCart } from "@/lib/api";
import { recordEvent } from "@/lib/events";
import { formatMoney } from "@/lib/format";
import type { Cart, CartLine } from "@/lib/types";
import { ConfirmDialog } from "./confirm-dialog";
import { EmptyState, ErrorState, LoadingState } from "./screen-states";
import { RecommendationRail } from "./recommendations";

export function CartScreen() {
  const [cart, setCart] = useState<Cart | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [busyProduct, setBusyProduct] = useState("");
  const [removeId, setRemoveId] = useState("");
  const [retry, setRetry] = useState(0);

  const load = useCallback(async () => {
    try {
      setCart(await getCart());
      setError("");
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "Your cart could not be loaded.",
      );
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void Promise.resolve().then(load);
  }, [load, retry]);

  const selected = useMemo(
    () => cart?.items.find((item) => item.productId === removeId) ?? null,
    [cart, removeId],
  );

  async function changeQuantity(item: CartLine, nextQuantity: number) {
    if (nextQuantity < 1 || nextQuantity > item.stock) return;
    setBusyProduct(item.productId);
    setError("");
    try {
      const updated = await updateCart(item.productId, nextQuantity);
      setCart(updated);
      await recordEvent(
        nextQuantity > item.quantity ? "add_to_cart" : "remove_from_cart",
        item.productId,
      );
      window.dispatchEvent(new Event("cart-updated"));
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "That quantity could not be saved.",
      );
    } finally {
      setBusyProduct("");
    }
  }

  async function confirmRemove() {
    if (!selected) return;
    setBusyProduct(selected.productId);
    setError("");
    try {
      const updated = await removeFromCart(selected.productId);
      setCart(updated);
      await recordEvent("remove_from_cart", selected.productId);
      window.dispatchEvent(new Event("cart-updated"));
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "This item could not be removed.",
      );
    } finally {
      setBusyProduct("");
      setRemoveId("");
    }
  }

  return (
    <div className="page-width page-top">
      <div className="page-heading">
        <p className="eyebrow">Almost yours</p>
        <h1>Your bag</h1>
        <p>Review your items before you check out.</p>
      </div>
      {loading && <LoadingState label="Loading your bag…" />}
      {!loading && error && (
        <ErrorState
          message={error}
          onRetry={() => {
            setLoading(true);
            setError("");
            setRetry((value) => value + 1);
          }}
        />
      )}
      {!loading && !error && cart?.items.length === 0 && (
        <EmptyState
          title="Your bag is taking a breather"
          message="Find something you love and it will be waiting here."
          action={
            <Link className="button button-primary" href="/products">
              Browse the store
            </Link>
          }
        />
      )}
      {!loading && !error && cart && cart.items.length > 0 && (
        <div className="cart-layout">
          <div className="cart-list">
            {cart.items.map((item) => (
              <article className="cart-row" key={item.productId}>
                <Image
                  alt={item.name}
                  height={120}
                  onError={(event) => {
                    event.currentTarget.src = "/placeholder-product.svg";
                  }}
                  src={getImageUrl(item.imageUrl)}
                  unoptimized
                  width={160}
                />
                <div className="cart-item">
                  <h2>
                    <Link href={`/products/${item.productId}`}>
                      {item.name}
                    </Link>
                  </h2>
                  <p>
                    {formatMoney(item.unitPriceMinor)} each · {item.stock}{" "}
                    available
                  </p>
                  <div className="cart-actions">
                    <button
                      aria-label={`Decrease quantity of ${item.name}`}
                      className="button button-secondary button-small"
                      disabled={
                        busyProduct === item.productId || item.quantity <= 1
                      }
                      onClick={() =>
                        void changeQuantity(item, item.quantity - 1)
                      }
                      type="button"
                    >
                      −
                    </button>
                    <output
                      aria-label={`Quantity of ${item.name}`}
                      className="quantity-display"
                    >
                      {item.quantity}
                    </output>
                    <button
                      aria-label={`Increase quantity of ${item.name}`}
                      className="button button-secondary button-small"
                      disabled={
                        busyProduct === item.productId ||
                        item.quantity >= item.stock
                      }
                      onClick={() =>
                        void changeQuantity(item, item.quantity + 1)
                      }
                      type="button"
                    >
                      +
                    </button>
                    <button
                      className="button button-ghost button-small"
                      disabled={busyProduct === item.productId}
                      onClick={() => setRemoveId(item.productId)}
                      type="button"
                    >
                      Remove
                    </button>
                  </div>
                </div>
                <span className="cart-line-total">
                  {formatMoney(item.unitPriceMinor * item.quantity)}
                </span>
              </article>
            ))}
          </div>
          <aside className="summary-card" aria-label="Order summary">
            <h2>Order summary</h2>
            <div className="summary-line">
              <span>Subtotal</span>
              <span>{formatMoney(cart.totalMinor)}</span>
            </div>
            <div className="summary-line">
              <span>Delivery</span>
              <span>Calculated at checkout</span>
            </div>
            <div className="summary-line summary-total">
              <span>Total</span>
              <span>{formatMoney(cart.totalMinor)}</span>
            </div>
            <Link className="button button-primary" href="/checkout">
              Continue to checkout
            </Link>
            <Link className="text-link" href="/products">
              Keep shopping
            </Link>
          </aside>
        </div>
      )}
      {!loading && cart && cart.items.length > 0 && (
        <RecommendationRail
          excludeIds={cart.items.map((item) => item.productId)}
          title="Goes well with"
        />
      )}
      <ConfirmDialog
        busy={busyProduct === removeId}
        confirmLabel="Remove item"
        message={
          selected
            ? `Remove ${selected.name} from your bag?`
            : "Remove this item from your bag?"
        }
        onClose={() => setRemoveId("")}
        onConfirm={() => void confirmRemove()}
        open={Boolean(selected)}
        title="Remove from bag?"
      />
    </div>
  );
}
