"use client";

import Link from "next/link";
import { useCallback, useEffect, useRef, useState } from "react";
import { useRouter } from "next/navigation";
import { ApiError, checkout, getCart, getCurrentUser } from "@/lib/api";
import { formatMoney } from "@/lib/format";
import type { Cart, CheckoutInput, User } from "@/lib/types";
import { ErrorState, EmptyState, LoadingState } from "./screen-states";

export function CheckoutScreen() {
  const router = useRouter();
  const [cart, setCart] = useState<Cart | null>(null);
  const [user, setUser] = useState<User | null>(null);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [success, setSuccess] = useState(false);
  const idempotencyKey = useRef("");

  const load = useCallback(async () => {
    try {
      const cartData = await getCart();
      setCart(cartData);
      try {
        setUser(await getCurrentUser());
      } catch (cause) {
        if (cause instanceof ApiError && cause.status === 401) setUser(null);
        else throw cause;
      }
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "Checkout could not be loaded.",
      );
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void Promise.resolve().then(load);
  }, [load]);

  async function handleSubmit(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!user) {
      setError(
        "Sign in or create an account to place your order. Your guest bag will be merged after sign-in.",
      );
      return;
    }
    const data = new FormData(event.currentTarget);
    const input: CheckoutInput = {
      addressName: String(data.get("addressName") ?? ""),
      addressLine1: String(data.get("addressLine1") ?? ""),
      addressLine2: String(data.get("addressLine2") ?? ""),
      city: String(data.get("city") ?? ""),
      region: String(data.get("region") ?? ""),
      postalCode: String(data.get("postalCode") ?? ""),
      paymentOutcome: String(
        data.get("paymentOutcome") ?? "success",
      ) as CheckoutInput["paymentOutcome"],
    };
    if (!idempotencyKey.current)
      idempotencyKey.current = window.crypto.randomUUID();
    setBusy(true);
    setError("");
    setSuccess(false);
    try {
      const order = await checkout(input, idempotencyKey.current);
      setSuccess(true);
      window.dispatchEvent(new Event("cart-updated"));
      router.push(`/orders?placed=${encodeURIComponent(order.id)}`);
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "Your order could not be placed.",
      );
    } finally {
      setBusy(false);
    }
  }

  if (loading)
    return (
      <div className="page-width page-top">
        <LoadingState label="Preparing checkout…" />
      </div>
    );
  if (error && !cart)
    return (
      <div className="page-width page-top">
        <ErrorState message={error} onRetry={() => void load()} />
      </div>
    );
  if (!cart || cart.items.length === 0) {
    return (
      <div className="page-width page-top">
        <EmptyState
          title="Your bag is empty"
          message="Add a few things you love before checking out."
          action={
            <Link className="button button-primary" href="/products">
              Browse the store
            </Link>
          }
        />
      </div>
    );
  }
  if (!user) {
    return (
      <div className="page-width page-top">
        <div className="page-heading">
          <p className="eyebrow">A quick sign-in first</p>
          <h1>Checkout</h1>
        </div>
        {error && <ErrorState message={error} />}
        <div className="empty-state">
          <h2>Your guest bag is safe</h2>
          <p>
            Create an account or sign in to finish checkout. We’ll bring your
            bag with you.
          </p>
          <div className="button-row">
            <Link
              className="button button-primary"
              href="/login?returnTo=%2Fcheckout"
            >
              Sign in
            </Link>
            <Link
              className="button button-secondary"
              href="/register?returnTo=%2Fcheckout"
            >
              Create an account
            </Link>
          </div>
        </div>
      </div>
    );
  }

  return (
    <div className="page-width page-top">
      <div className="page-heading">
        <p className="eyebrow">The final step</p>
        <h1>Checkout</h1>
        <p>Delivery details and a simulated payment, all in one place.</p>
      </div>
      <div className="checkout-layout">
        <form className="admin-form checkout-form" onSubmit={handleSubmit}>
          {error && <ErrorState message={error} />}
          {success && (
            <p className="notice-box" role="status">
              Order placed. Your cart is now clear.
            </p>
          )}
          <h2>Delivery address</h2>
          <div className="form-grid">
            <div className="field form-wide">
              <label htmlFor="address-name">Full name</label>
              <input
                autoComplete="name"
                id="address-name"
                maxLength={120}
                minLength={2}
                name="addressName"
                required
              />
            </div>
            <div className="field form-wide">
              <label htmlFor="address-line1">Address</label>
              <input
                autoComplete="address-line1"
                id="address-line1"
                maxLength={180}
                minLength={3}
                name="addressLine1"
                required
              />
            </div>
            <div className="field form-wide">
              <label htmlFor="address-line2">
                Apartment, suite, etc.{" "}
                <span className="product-category">Optional</span>
              </label>
              <input
                autoComplete="address-line2"
                id="address-line2"
                maxLength={180}
                name="addressLine2"
              />
            </div>
            <div className="field">
              <label htmlFor="address-city">City</label>
              <input
                autoComplete="address-level2"
                id="address-city"
                maxLength={100}
                minLength={2}
                name="city"
                required
              />
            </div>
            <div className="field">
              <label htmlFor="address-region">State / region</label>
              <input
                autoComplete="address-level1"
                id="address-region"
                maxLength={100}
                minLength={2}
                name="region"
                required
              />
            </div>
            <div className="field">
              <label htmlFor="address-postal">Postal code</label>
              <input
                autoComplete="postal-code"
                id="address-postal"
                maxLength={24}
                minLength={3}
                name="postalCode"
                required
              />
            </div>
          </div>
          <fieldset className="payment-options">
            <legend className="field-label">Simulated payment</legend>
            <label className="payment-option">
              <input
                defaultChecked
                name="paymentOutcome"
                type="radio"
                value="success"
              />
              <span>
                <strong>Payment succeeds</strong>
                <small>Complete this demo order.</small>
              </span>
            </label>
            <label className="payment-option">
              <input name="paymentOutcome" type="radio" value="failure" />
              <span>
                <strong>Payment is declined</strong>
                <small>Your bag and stock remain unchanged.</small>
              </span>
            </label>
          </fieldset>
          <button
            className="button button-primary"
            disabled={busy}
            type="submit"
          >
            {busy ? "Placing order…" : "Place order"}
          </button>
        </form>
        <aside className="summary-card" aria-label="Order summary">
          <h2>Your items</h2>
          {cart.items.map((item) => (
            <div className="summary-line" key={item.productId}>
              <span>
                {item.name} × {item.quantity}
              </span>
              <span>{formatMoney(item.unitPriceMinor * item.quantity)}</span>
            </div>
          ))}
          <div className="summary-line summary-total">
            <span>Total</span>
            <span>{formatMoney(cart.totalMinor)}</span>
          </div>
          <p className="product-category">
            Prices and stock are confirmed by the store when you place the
            order.
          </p>
        </aside>
      </div>
    </div>
  );
}
