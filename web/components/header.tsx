"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { useCallback, useEffect, useState } from "react";
import { getCart, getCurrentUser, signOut } from "@/lib/api";
import type { User } from "@/lib/types";

export function Header() {
  const pathname = usePathname();
  const router = useRouter();
  const [user, setUser] = useState<User | null>(null);
  const [cartCount, setCartCount] = useState(0);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  const refresh = useCallback(async () => {
    const [account, cart] = await Promise.allSettled([
      getCurrentUser(),
      getCart(),
    ]);
    setUser(account.status === "fulfilled" ? account.value : null);
    setCartCount(
      cart.status === "fulfilled"
        ? cart.value.items.reduce((sum, item) => sum + item.quantity, 0)
        : 0,
    );
  }, []);

  useEffect(() => {
    void Promise.resolve().then(refresh);
    const updateCart = () => void refresh();
    window.addEventListener("cart-updated", updateCart);
    return () => window.removeEventListener("cart-updated", updateCart);
  }, [pathname, refresh]);

  async function handleSignOut() {
    setBusy(true);
    setError("");
    try {
      await signOut();
      setUser(null);
      router.push("/");
      router.refresh();
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not sign out.");
    } finally {
      setBusy(false);
    }
  }

  return (
    <header className="site-header">
      <div className="page-width header-inner">
        <Link className="brand" href="/" aria-label="Smartstore home">
          smart<span>store</span>
        </Link>
        <nav className="main-nav" aria-label="Main navigation">
          <Link href="/products">Shop all</Link>
          <Link href="/#categories">Categories</Link>
          {user && <Link href="/orders">Orders</Link>}
          {user?.role === "Admin" && <Link href="/admin">Admin</Link>}
        </nav>
        <div className="header-actions">
          {user ? (
            <>
              <span className="header-user">
                Hi, {user.email.split("@")[0]}
              </span>
              <button
                className="header-link"
                disabled={busy}
                onClick={handleSignOut}
                type="button"
              >
                {busy ? "Signing out…" : "Sign out"}
              </button>
            </>
          ) : (
            <Link
              className="header-link"
              href={`/login?returnTo=${encodeURIComponent(pathname)}`}
            >
              Sign in
            </Link>
          )}
          <Link
            className="cart-link"
            href="/cart"
            aria-label={`Cart, ${cartCount} items`}
          >
            Bag <span className="cart-count">{cartCount}</span>
          </Link>
        </div>
      </div>
      {error && (
        <p className="page-width error-box" role="status">
          {error}
        </p>
      )}
    </header>
  );
}
