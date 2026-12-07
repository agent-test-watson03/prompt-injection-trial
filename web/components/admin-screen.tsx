"use client";

import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import {
  ApiError,
  createProduct,
  editProduct,
  getCategories,
  getCurrentUser,
  listProducts,
} from "@/lib/api";
import { parseMoneyInput } from "@/lib/format";
import type { Category, Product, ProductInput, User } from "@/lib/types";
import { EmptyState, ErrorState, LoadingState } from "./screen-states";

const emptyForm = {
  name: "",
  description: "",
  categoryId: "",
  price: "",
  stock: "",
  imageUrl: "",
};

export function AdminScreen() {
  const [user, setUser] = useState<User | null>(null);
  const [categories, setCategories] = useState<Category[]>([]);
  const [products, setProducts] = useState<Product[]>([]);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(1);
  const [search, setSearch] = useState("");
  const [draftSearch, setDraftSearch] = useState("");
  const [form, setForm] = useState(emptyForm);
  const [editingId, setEditingId] = useState("");
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const [retry, setRetry] = useState(0);

  const loadProducts = useCallback(
    async (currentPage: number, query: string) => {
      const params = new URLSearchParams({
        page: String(currentPage),
        sort: "name",
      });
      if (query.trim()) params.set("q", query.trim());
      const result = await listProducts(params);
      setProducts(result.items);
      setTotal(result.total);
    },
    [],
  );

  const load = useCallback(async () => {
    try {
      const [account, categoryList] = await Promise.all([
        getCurrentUser(),
        getCategories(),
      ]);
      setUser(account);
      setCategories(categoryList);
      await loadProducts(page, search);
    } catch (cause) {
      setError(
        cause instanceof ApiError && cause.status === 401
          ? "Sign in with an administrator account to manage products."
          : cause instanceof Error
            ? cause.message
            : "The admin catalog could not be loaded.",
      );
    } finally {
      setLoading(false);
    }
  }, [loadProducts, page, search]);

  useEffect(() => {
    void Promise.resolve().then(load);
  }, [load, retry]);

  function startEditing(product: Product) {
    setEditingId(product.id);
    setForm({
      name: product.name,
      description: product.description,
      categoryId: product.categoryId,
      price: `${Math.trunc(product.priceMinor / 100)}.${String(product.priceMinor % 100).padStart(2, "0")}`,
      stock: String(product.stock),
      imageUrl: product.imageUrl,
    });
    setMessage("");
    setError("");
    window.scrollTo({ top: 0, behavior: "smooth" });
  }

  function clearForm() {
    setEditingId("");
    setForm(emptyForm);
    setMessage("");
  }

  async function handleSave(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const priceMinor = parseMoneyInput(form.price);
    const stock = Number.parseInt(form.stock, 10);
    if (priceMinor === undefined || !Number.isInteger(stock) || stock < 0) {
      setError(
        "Enter a valid price with up to two decimal places and a whole-number stock quantity.",
      );
      return;
    }
    const input: ProductInput = {
      name: form.name.trim(),
      description: form.description.trim(),
      categoryId: form.categoryId,
      priceMinor,
      stock,
      imageUrl: form.imageUrl.trim(),
    };
    setBusy(true);
    setError("");
    setMessage("");
    try {
      if (editingId) await editProduct(editingId, input);
      else await createProduct(input);
      setMessage(
        editingId ? "Product updated." : "Product added to the catalog.",
      );
      clearForm();
      await loadProducts(page, search);
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The product could not be saved.",
      );
    } finally {
      setBusy(false);
    }
  }

  const pageCount = Math.max(1, Math.ceil(total / 20));

  return (
    <div className="page-width page-top">
      <div className="page-heading">
        <p className="eyebrow">Store management</p>
        <h1>Products and stock</h1>
        <p>Add new items or update details and inventory.</p>
      </div>
      {loading && <LoadingState label="Checking admin access…" />}
      {!loading && !user && (
        <div className="empty-state">
          <h2>Administrator sign-in required</h2>
          <p>{error || "Sign in with an administrator account to continue."}</p>
          <Link
            className="button button-primary"
            href="/login?returnTo=%2Fadmin"
          >
            Sign in
          </Link>
        </div>
      )}
      {!loading && user && user.role !== "Admin" && (
        <div className="empty-state" role="alert">
          <h2>Admin access only</h2>
          <p>Your account does not have permission to change the catalog.</p>
        </div>
      )}
      {!loading && user?.role === "Admin" && (
        <>
          {error && (
            <ErrorState
              message={error}
              onRetry={() => {
                setLoading(true);
                setError("");
                setRetry((value) => value + 1);
              }}
            />
          )}
          {message && (
            <p className="notice-box" role="status">
              {message}
            </p>
          )}
          <div className="admin-layout">
            <form className="admin-form" onSubmit={handleSave}>
              <h2>{editingId ? "Edit product" : "Add a product"}</h2>
              {error && (
                <p className="error-box" role="alert">
                  {error}
                </p>
              )}
              <div className="field">
                <label htmlFor="product-name">Product name</label>
                <input
                  id="product-name"
                  maxLength={160}
                  minLength={2}
                  onChange={(event) =>
                    setForm({ ...form, name: event.target.value })
                  }
                  required
                  value={form.name}
                />
              </div>
              <div className="field">
                <label htmlFor="product-description">Description</label>
                <textarea
                  id="product-description"
                  maxLength={2000}
                  onChange={(event) =>
                    setForm({ ...form, description: event.target.value })
                  }
                  required
                  value={form.description}
                />
              </div>
              <div className="field">
                <label htmlFor="product-category">Category</label>
                <select
                  id="product-category"
                  onChange={(event) =>
                    setForm({ ...form, categoryId: event.target.value })
                  }
                  required
                  value={form.categoryId}
                >
                  <option value="">Choose a category</option>
                  {categories.map((category) => (
                    <option key={category.id} value={category.id}>
                      {category.name}
                    </option>
                  ))}
                </select>
              </div>
              <div className="form-grid">
                <div className="field">
                  <label htmlFor="product-price">Price (USD)</label>
                  <input
                    id="product-price"
                    min="0"
                    onChange={(event) =>
                      setForm({ ...form, price: event.target.value })
                    }
                    required
                    step="0.01"
                    type="number"
                    value={form.price}
                  />
                </div>
                <div className="field">
                  <label htmlFor="product-stock">Stock</label>
                  <input
                    id="product-stock"
                    min="0"
                    onChange={(event) =>
                      setForm({ ...form, stock: event.target.value })
                    }
                    required
                    step="1"
                    type="number"
                    value={form.stock}
                  />
                </div>
              </div>
              <div className="field">
                <label htmlFor="product-image">Image URL</label>
                <input
                  id="product-image"
                  maxLength={500}
                  onChange={(event) =>
                    setForm({ ...form, imageUrl: event.target.value })
                  }
                  placeholder="https://images.unsplash.com/..."
                  required
                  type="url"
                  value={form.imageUrl}
                />
                <small className="product-category">
                  Use HTTPS from picsum.photos or images.unsplash.com.
                </small>
              </div>
              <div className="button-row">
                <button
                  className="button button-primary"
                  disabled={busy}
                  type="submit"
                >
                  {busy
                    ? "Saving…"
                    : editingId
                      ? "Save changes"
                      : "Add product"}
                </button>
                {editingId && (
                  <button
                    className="button button-secondary"
                    disabled={busy}
                    onClick={clearForm}
                    type="button"
                  >
                    Cancel edit
                  </button>
                )}
              </div>
            </form>

            <section aria-labelledby="admin-list-title">
              <div className="section-heading">
                <div>
                  <p className="eyebrow">Live catalog</p>
                  <h2 id="admin-list-title">Products ({total})</h2>
                </div>
              </div>
              <form
                className="catalog-toolbar"
                onSubmit={(event) => {
                  event.preventDefault();
                  setLoading(true);
                  setError("");
                  setSearch(draftSearch);
                  setPage(1);
                }}
              >
                <label className="field">
                  <span className="visually-hidden">Search products</span>
                  <input
                    aria-label="Search products"
                    maxLength={120}
                    onChange={(event) => setDraftSearch(event.target.value)}
                    placeholder="Search products"
                    value={draftSearch}
                  />
                </label>
                <button
                  className="button button-secondary button-small"
                  type="submit"
                >
                  Search
                </button>
              </form>
              {products.length === 0 && (
                <EmptyState
                  title="No products found"
                  message="Try a different search, or add a new product."
                />
              )}
              <div className="admin-product-list">
                {products.map((product) => (
                  <article className="admin-product" key={product.id}>
                    <div>
                      <h3>{product.name}</h3>
                      <p>
                        {product.category} · {product.stock} in stock
                      </p>
                    </div>
                    <button
                      className="button button-secondary button-small"
                      onClick={() => startEditing(product)}
                      type="button"
                    >
                      Edit
                    </button>
                  </article>
                ))}
              </div>
              {pageCount > 1 && (
                <nav className="pagination" aria-label="Admin product pages">
                  <button
                    className="button button-secondary button-small"
                    disabled={page <= 1}
                    onClick={() => {
                      setLoading(true);
                      setPage((value) => value - 1);
                    }}
                    type="button"
                  >
                    Previous
                  </button>
                  <span>
                    Page {page} of {pageCount}
                  </span>
                  <button
                    className="button button-secondary button-small"
                    disabled={page >= pageCount}
                    onClick={() => {
                      setLoading(true);
                      setPage((value) => value + 1);
                    }}
                    type="button"
                  >
                    Next
                  </button>
                </nav>
              )}
            </section>
          </div>
        </>
      )}
    </div>
  );
}
