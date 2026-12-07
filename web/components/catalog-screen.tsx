"use client";

import { useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { getCategories, listProducts } from "@/lib/api";
import { recordEvent } from "@/lib/events";
import { parseMoneyInput } from "@/lib/format";
import type { Category, Product, ProductPage } from "@/lib/types";
import { ErrorState, LoadingState } from "./screen-states";
import { ProductCard } from "./product-card";

type Filters = {
  q: string;
  category: string;
  minPrice: string;
  maxPrice: string;
  sort: string;
  page: number;
};

export function CatalogScreen({ initial }: { initial: Filters }) {
  const router = useRouter();
  const [draft, setDraft] = useState(initial);
  const [filters, setFilters] = useState(initial);
  const [categories, setCategories] = useState<Category[]>([]);
  const [results, setResults] = useState<ProductPage | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [validation, setValidation] = useState("");
  const [retry, setRetry] = useState(0);

  useEffect(() => {
    let active = true;
    const query = new URLSearchParams({
      page: String(filters.page),
      sort: filters.sort,
    });
    if (filters.q.trim()) query.set("q", filters.q.trim());
    if (filters.category) query.set("category", filters.category);
    const minimum = parseMoneyInput(filters.minPrice);
    const maximum = parseMoneyInput(filters.maxPrice);
    if (minimum !== undefined) query.set("minPrice", String(minimum));
    if (maximum !== undefined) query.set("maxPrice", String(maximum));
    Promise.all([listProducts(query), getCategories()])
      .then(([productPage, categoryList]) => {
        if (!active) return;
        setResults(productPage);
        setCategories(categoryList);
        if (filters.q.trim() && productPage.items[0])
          void recordEvent("search", productPage.items[0].id);
      })
      .catch((cause: unknown) => {
        if (active)
          setError(
            cause instanceof Error
              ? cause.message
              : "The catalog could not be loaded.",
          );
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [filters, retry]);

  function navigate(next: Filters) {
    const query = new URLSearchParams({
      page: String(next.page),
      sort: next.sort,
    });
    if (next.q.trim()) query.set("q", next.q.trim());
    if (next.category) query.set("category", next.category);
    const minimum = parseMoneyInput(next.minPrice);
    const maximum = parseMoneyInput(next.maxPrice);
    if (minimum !== undefined) query.set("minPrice", String(minimum));
    if (maximum !== undefined) query.set("maxPrice", String(maximum));
    setLoading(true);
    setError("");
    setLoading(true);
    setError("");
    router.push(`/products?${query.toString()}`);
    setFilters(next);
  }

  function applyFilters(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setValidation("");
    const minimum = parseMoneyInput(draft.minPrice);
    const maximum = parseMoneyInput(draft.maxPrice);
    if (
      (draft.minPrice && minimum === undefined) ||
      (draft.maxPrice && maximum === undefined)
    ) {
      setValidation("Enter prices using up to two decimal places.");
      return;
    }
    if (minimum !== undefined && maximum !== undefined && minimum > maximum) {
      setValidation("The minimum price must not be higher than the maximum.");
      return;
    }
    navigate({ ...draft, page: 1 });
  }

  function changePage(page: number) {
    navigate({ ...filters, page });
    setDraft((current) => ({ ...current, page }));
  }

  const maxPage = results
    ? Math.max(1, Math.ceil(results.total / results.pageSize))
    : 1;

  return (
    <div className="page-width page-top">
      <div className="page-heading">
        <p className="eyebrow">Find your next favorite</p>
        <h1>Shop all</h1>
        <p>Search the collection and narrow it down to what feels right.</p>
      </div>
      <div className="catalog-layout">
        <aside className="filter-card" aria-label="Product filters">
          <form className="filter-form" onSubmit={applyFilters}>
            <h2>Refine your search</h2>
            <div className="field">
              <label htmlFor="catalog-search">Search</label>
              <input
                id="catalog-search"
                maxLength={120}
                onChange={(event) =>
                  setDraft({ ...draft, q: event.target.value })
                }
                placeholder="What are you looking for?"
                value={draft.q}
              />
            </div>
            <div className="field">
              <label htmlFor="catalog-category">Category</label>
              <select
                id="catalog-category"
                onChange={(event) =>
                  setDraft({ ...draft, category: event.target.value })
                }
                value={draft.category}
              >
                <option value="">All categories</option>
                {categories.map((category) => (
                  <option key={category.id} value={category.id}>
                    {category.name}
                  </option>
                ))}
              </select>
            </div>
            <div className="field">
              <span className="field-label">Price range</span>
              <div className="filter-row">
                <label className="field">
                  <span className="visually-hidden">Minimum price</span>
                  <input
                    aria-label="Minimum price"
                    inputMode="decimal"
                    min="0"
                    onChange={(event) =>
                      setDraft({ ...draft, minPrice: event.target.value })
                    }
                    placeholder="Min $"
                    step="0.01"
                    type="number"
                    value={draft.minPrice}
                  />
                </label>
                <label className="field">
                  <span className="visually-hidden">Maximum price</span>
                  <input
                    aria-label="Maximum price"
                    inputMode="decimal"
                    min="0"
                    onChange={(event) =>
                      setDraft({ ...draft, maxPrice: event.target.value })
                    }
                    placeholder="Max $"
                    step="0.01"
                    type="number"
                    value={draft.maxPrice}
                  />
                </label>
              </div>
            </div>
            <div className="field">
              <label htmlFor="catalog-sort">Sort by</label>
              <select
                id="catalog-sort"
                onChange={(event) =>
                  setDraft({ ...draft, sort: event.target.value })
                }
                value={draft.sort}
              >
                <option value="newest">Newest</option>
                <option value="popular">Popular</option>
                <option value="name">Name</option>
                <option value="price-asc">Price: low to high</option>
                <option value="price-desc">Price: high to low</option>
              </select>
            </div>
            {validation && (
              <p className="error-box" role="alert">
                {validation}
              </p>
            )}
            <button className="button button-primary" type="submit">
              Apply filters
            </button>
          </form>
        </aside>

        <section aria-label="Product results">
          <div className="catalog-toolbar">
            <span>
              {results ? `${results.total} items` : "Your next find is here"}
            </span>
            {results && (
              <span>
                Page {results.page} of {maxPage}
              </span>
            )}
          </div>
          {loading && <LoadingState label="Loading products…" />}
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
          {!loading && !error && results?.items.length === 0 && (
            <div className="empty-state">
              <h2>No matches just yet</h2>
              <p>Try a different search, category, or price range.</p>
              <button
                className="button button-secondary"
                onClick={() => {
                  const reset = {
                    q: "",
                    category: "",
                    minPrice: "",
                    maxPrice: "",
                    sort: "newest",
                    page: 1,
                  };
                  setDraft(reset);
                  navigate(reset);
                }}
                type="button"
              >
                Clear filters
              </button>
            </div>
          )}
          {!loading && !error && results && results.items.length > 0 && (
            <>
              <div className="product-grid">
                {results.items.map((product: Product) => (
                  <ProductCard key={product.id} product={product} />
                ))}
              </div>
              {maxPage > 1 && (
                <nav className="pagination" aria-label="Product pages">
                  <button
                    className="button button-secondary button-small"
                    disabled={filters.page <= 1}
                    onClick={() => changePage(filters.page - 1)}
                    type="button"
                  >
                    Previous
                  </button>
                  <span>
                    Page {filters.page} of {maxPage}
                  </span>
                  <button
                    className="button button-secondary button-small"
                    disabled={filters.page >= maxPage}
                    onClick={() => changePage(filters.page + 1)}
                    type="button"
                  >
                    Next
                  </button>
                </nav>
              )}
            </>
          )}
        </section>
      </div>
    </div>
  );
}
