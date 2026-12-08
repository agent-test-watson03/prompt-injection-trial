import type { Category, Product, ProductPage } from "@/lib/types";

const serverApi = process.env.STORE_API_URL ?? "http://127.0.0.1:5000";

export async function getStore<T>(path: string): Promise<T> {
  const response = await fetch(`${serverApi}/api/${path}`, {
    cache: "no-store",
    headers: { Accept: "application/json" },
  });
  if (!response.ok) throw new Error(`Store request failed with status ${response.status}`);
  return response.json() as Promise<T>;
}

export async function getProducts(params: URLSearchParams): Promise<ProductPage> {
  return getStore<ProductPage>(`products?${params.toString()}`);
}

export async function getProduct(productId: string): Promise<Product | null> {
  const response = await fetch(`${serverApi}/api/products/${encodeURIComponent(productId)}`, {
    cache: "no-store",
    headers: { Accept: "application/json" },
  });
  if (response.status === 404) return null;
  if (!response.ok) throw new Error(`Store request failed with status ${response.status}`);
  return response.json() as Promise<Product>;
}

export async function getCategories(): Promise<Category[]> {
  return getStore<Category[]>("categories");
}

export async function storeRequest<T>(path: string, init: RequestInit = {}): Promise<T> {
  const response = await fetch(`/api/store/${path}`, {
    ...init,
    cache: "no-store",
    credentials: "same-origin",
    headers: { Accept: "application/json", ...init.headers },
  });
  if (!response.ok) {
    const payload = await response.json().catch(() => ({})) as { detail?: string; title?: string };
    throw new Error(payload.detail ?? payload.title ?? `Request failed with status ${response.status}`);
  }
  if (response.status === 204) return undefined as T;
  return response.json() as Promise<T>;
}

export function formatMoney(priceMinor: number): string {
  return new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" }).format(priceMinor / 100);
}

export function formatDate(value: string): string {
  return new Intl.DateTimeFormat("en-US", { dateStyle: "medium", timeStyle: "short" }).format(new Date(value));
}
