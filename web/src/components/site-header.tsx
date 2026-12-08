"use client";

import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import { storeRequest } from "@/lib/store";
import type { Cart } from "@/lib/types";

export function SiteHeader() {
  const [cartCount, setCartCount] = useState(0);
  const refreshCart = useCallback(async () => {
    try {
      const cart = await storeRequest<Cart>("cart");
      setCartCount(cart.itemCount);
    } catch {
      setCartCount(0);
    }
  }, []);

  useEffect(() => {
    void refreshCart();
    window.addEventListener("store:cart-changed", refreshCart);
    return () => window.removeEventListener("store:cart-changed", refreshCart);
  }, [refreshCart]);

  return (
    <header className="border-b border-border bg-card">
      <div className="mx-auto flex max-w-7xl flex-wrap items-center justify-between gap-4 px-4 py-4 sm:px-6">
        <Link href="/" className="font-heading text-xl font-semibold tracking-tight text-foreground">
          Smart Storefront
        </Link>
        <nav aria-label="Main navigation" className="flex flex-wrap items-center gap-3 text-sm font-medium sm:gap-6">
          <Link href="/products" className="rounded-md p-2 hover:text-primary focus-visible:outline-2 focus-visible:outline-ring">Shop</Link>
          <Link href="/orders" className="rounded-md p-2 hover:text-primary focus-visible:outline-2 focus-visible:outline-ring">Orders</Link>
          <Link href="/admin" className="rounded-md p-2 hover:text-primary focus-visible:outline-2 focus-visible:outline-ring">Admin</Link>
          <Link href="/login" className="rounded-md p-2 hover:text-primary focus-visible:outline-2 focus-visible:outline-ring">Sign in</Link>
          <Link href="/cart" className="rounded-full bg-primary px-4 py-2 text-primary-foreground hover:opacity-90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring">
            Cart <span aria-label={`${cartCount} items`}>({cartCount})</span>
          </Link>
        </nav>
      </div>
    </header>
  );
}
