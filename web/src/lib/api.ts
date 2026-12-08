export type Product = {
  id: string;
  name: string;
  description: string;
  priceCents: number;
  stock: number;
  categoryId: string;
  categoryName: string;
  imageUrl: string;
};

export type CartLine = { product: Product; quantity: number; lineTotalCents: number };
export type Cart = { items: CartLine[]; totalCents: number };
export type User = { id: string; email: string; role: 'Customer' | 'Admin' };
export type Recommendation = { product: Product; reason: string; score: number };
export type ProductPage = { items: Product[]; page: number; pageSize: number; total: number; pages: number };

export class RequestError extends Error {
  constructor(message: string, readonly status: number) { super(message); }
}

export async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  const response = await fetch(path, {
    ...init,
    credentials: 'same-origin',
    headers: { ...(init.body ? { 'Content-Type': 'application/json' } : {}), ...init.headers },
  });
  if (!response.ok) {
    const body = await response.json().catch(() => ({}));
    throw new RequestError(body.error || body.detail || `Request failed (${response.status})`, response.status);
  }
  if (response.status === 204) return undefined as T;
  return response.json() as Promise<T>;
}

export const storePath = (path: string) => `/api/store${path}`;
export const getProduct = (id: string) => request<Product>(storePath(`/products/${encodeURIComponent(id)}`));
export const getCart = () => request<Cart>(storePath('/cart'));

export function emitEvent(eventType: 'view' | 'search' | 'add_to_cart' | 'remove_from_cart', productId: string, sessionId: string, userId?: string) {
  const body = { eventId: crypto.randomUUID(), eventType, sessionId, userId: userId || null, productId, occurredAt: new Date().toISOString() };
  void fetch('/api/events/events', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body), keepalive: true }).catch(() => undefined);
}

export function money(cents: number) {
  return new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' }).format(cents / 100);
}
