"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { submitCredentials } from "@/lib/api";

export function AuthScreen({
  mode,
  returnTo = "/",
}: {
  mode: "login" | "register";
  returnTo?: string;
}) {
  const router = useRouter();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const registering = mode === "register";
  const safeReturnTo =
    returnTo.startsWith("/") && !returnTo.startsWith("//") ? returnTo : "/";

  async function handleSubmit(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const data = new FormData(event.currentTarget);
    const email = String(data.get("email") ?? "").trim();
    const password = String(data.get("password") ?? "");
    setBusy(true);
    setError("");
    try {
      await submitCredentials(mode, email, password);
      window.dispatchEvent(new Event("cart-updated"));
      router.push(safeReturnTo);
      router.refresh();
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "Your account could not be verified.",
      );
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="auth-wrap">
      <section className="auth-card" aria-labelledby="auth-heading">
        <p className="eyebrow">Welcome to smartstore</p>
        <h1 id="auth-heading">
          {registering ? "Create your account" : "Welcome back"}
        </h1>
        <p>
          {registering
            ? "A few details and your bag will come with you."
            : "Sign in to see your orders and finish checkout."}
        </p>
        <form className="auth-form" onSubmit={handleSubmit}>
          {error && (
            <p className="error-box" role="alert">
              {error}
            </p>
          )}
          <div className="field">
            <label htmlFor="email">Email address</label>
            <input
              autoComplete="email"
              autoFocus
              id="email"
              maxLength={254}
              name="email"
              required
              type="email"
            />
          </div>
          <div className="field">
            <label htmlFor="password">Password</label>
            <input
              autoComplete={registering ? "new-password" : "current-password"}
              id="password"
              maxLength={128}
              minLength={12}
              name="password"
              required
              type="password"
            />
          </div>
          {registering && (
            <p className="product-category">Use at least 12 characters.</p>
          )}
          <button
            className="button button-primary"
            disabled={busy}
            type="submit"
          >
            {busy ? "Please wait…" : registering ? "Create account" : "Sign in"}
          </button>
        </form>
        <p className="auth-switch">
          {registering ? "Already have an account? " : "New to smartstore? "}
          <Link
            href={`${registering ? "/login" : "/register"}?returnTo=${encodeURIComponent(safeReturnTo)}`}
          >
            {registering ? "Sign in" : "Create an account"}
          </Link>
        </p>
      </section>
    </div>
  );
}
