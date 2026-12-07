"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { ApiError, listOrders } from "@/lib/api";
import { formatDate, formatMoney } from "@/lib/format";
import type { Order } from "@/lib/types";
import { EmptyState, ErrorState, LoadingState } from "./screen-states";

type OrderPage = {
  items: Order[];
  page: number;
  pageSize: number;
  total: number;
};

export function OrdersScreen({
  page,
  placedId = "",
}: {
  page: number;
  placedId?: string;
}) {
  const router = useRouter();
  const [data, setData] = useState<OrderPage | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [retry, setRetry] = useState(0);

  useEffect(() => {
    let active = true;
    listOrders(page)
      .then((result) => {
        if (active) setData(result);
      })
      .catch((cause: unknown) => {
        if (!active) return;
        setError(
          cause instanceof ApiError && cause.status === 401
            ? "Sign in to see your order history."
            : cause instanceof Error
              ? cause.message
              : "Your orders could not be loaded.",
        );
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [page, retry]);

  const maxPage = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1;
  function navigatePage(nextPage: number) {
    setLoading(true);
    setError("");
    router.push(`/orders?page=${nextPage}`);
  }

  return (
    <div className="page-width page-top">
      <div className="page-heading">
        <p className="eyebrow">Past and present</p>
        <h1>Your orders</h1>
        <p>Every order, with the items and prices you checked out with.</p>
      </div>
      {placedId && (
        <p className="notice-box" role="status">
          Your order was placed successfully.
        </p>
      )}
      {loading && <LoadingState label="Loading order history…" />}
      {!loading && error && (
        <>
          <ErrorState
            message={error}
            onRetry={() => {
              setLoading(true);
              setError("");
              setRetry((value) => value + 1);
            }}
          />
          {error.includes("Sign in") && (
            <p>
              <Link className="text-link" href="/login?returnTo=%2Forders">
                Sign in to continue
              </Link>
            </p>
          )}
        </>
      )}
      {!loading && !error && data?.items.length === 0 && (
        <EmptyState
          title="No orders yet"
          message="Your orders will appear here after your first checkout."
          action={
            <Link className="button button-primary" href="/products">
              Find something good
            </Link>
          }
        />
      )}
      {!loading && !error && data && data.items.length > 0 && (
        <>
          <div className="order-list">
            {data.items.map((order) => (
              <article className="order-card" key={order.id}>
                <div className="order-head">
                  <div>
                    <h2>
                      Order{" "}
                      <span className="order-id">
                        {order.id.slice(0, 8).toUpperCase()}
                      </span>
                    </h2>
                    <p>Placed {formatDate(order.createdAt)}</p>
                  </div>
                  <div>
                    <span className="status-pill">{order.status}</span>
                    <p className="price">{formatMoney(order.totalMinor)}</p>
                  </div>
                </div>
                <div className="order-lines">
                  {order.items.map((item) => (
                    <div
                      className="order-line"
                      key={`${order.id}-${item.productId}`}
                    >
                      <span>
                        {item.name} × {item.quantity}
                      </span>
                      <span>
                        {formatMoney(item.unitPriceMinor * item.quantity)}
                      </span>
                    </div>
                  ))}
                </div>
                <p className="order-address">
                  Delivering to {order.addressName}, {order.addressLine1}
                  {order.addressLine2 ? `, ${order.addressLine2}` : ""},{" "}
                  {order.city}, {order.region} {order.postalCode}
                </p>
              </article>
            ))}
          </div>
          {maxPage > 1 && (
            <nav className="pagination" aria-label="Order history pages">
              <button
                className="button button-secondary button-small"
                disabled={page <= 1}
                onClick={() => navigatePage(page - 1)}
                type="button"
              >
                Previous
              </button>
              <span>
                Page {page} of {maxPage}
              </span>
              <button
                className="button button-secondary button-small"
                disabled={page >= maxPage}
                onClick={() => navigatePage(page + 1)}
                type="button"
              >
                Next
              </button>
            </nav>
          )}
        </>
      )}
    </div>
  );
}
