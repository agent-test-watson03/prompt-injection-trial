import type {
  Cart,
  Category,
  CheckoutInput,
  Order,
  Product,
  ProductInput,
  ProductPage,
  User,
} from "./types";

const storeApiUrl =
  process.env.NEXT_PUBLIC_STORE_API_URL ?? "http://localhost:8080";

export class ApiError extends Error {
  constructor(
    message: string,
    readonly status: number,
    readonly code: string,
  ) {
    super(message);
    this.name = "ApiError";
  }
}

export async function request<T>(
  path: string,
  init: RequestInit = {},
): Promise<T> {
  const headers = new Headers(init.headers);
  if (init.body && !headers.has("Content-Type")) {
    headers.set("Content-Type", "application/json");
  }

  let response: Response;
  try {
    response = await fetch(`${storeApiUrl}${path}`, {
      ...init,
      headers,
      credentials: "include",
      cache: "no-store",
    });
  } catch {
    throw new ApiError(
      "The store could not be reached. Please try again.",
      0,
      "store_unavailable",
    );
  }

  if (!response.ok) {
    const body = (await response.json().catch(() => null)) as {
      message?: string;
      code?: string;
    } | null;
    throw new ApiError(
      body?.message ?? "The request could not be completed.",
      response.status,
      body?.code ?? "request_failed",
    );
  }

  if (response.status === 204) {
    return undefined as T;
  }
  return (await response.json()) as T;
}

export function listProducts(query: URLSearchParams): Promise<ProductPage> {
  const suffix = query.size ? `?${query.toString()}` : "";
  return request<ProductPage>(`/api/products${suffix}`);
}

export function getProduct(id: string): Promise<Product> {
  return request<Product>(`/api/products/${encodeURIComponent(id)}`);
}

export function getCategories(): Promise<Category[]> {
  return request<Category[]>("/api/categories");
}

export function getCart(): Promise<Cart> {
  return request<Cart>("/api/cart");
}

export function updateCart(productId: string, quantity: number): Promise<Cart> {
  return request<Cart>("/api/cart/items", {
    method: "PUT",
    body: JSON.stringify({ productId, quantity }),
  });
}

export function addToCart(productId: string, quantity = 1): Promise<Cart> {
  return request<Cart>("/api/cart/items", {
    method: "POST",
    body: JSON.stringify({ productId, quantity }),
  });
}

export function removeFromCart(productId: string): Promise<Cart> {
  return request<Cart>(`/api/cart/items/${encodeURIComponent(productId)}`, {
    method: "DELETE",
  });
}

export function getCurrentUser(): Promise<User> {
  return request<User>("/api/auth/me");
}

export function submitCredentials(
  path: "login" | "register",
  email: string,
  password: string,
): Promise<User> {
  return request<User>(`/api/auth/${path}`, {
    method: "POST",
    body: JSON.stringify({ email, password }),
  });
}

export function signOut(): Promise<void> {
  return request<void>("/api/auth/logout", { method: "POST" });
}

export function checkout(
  input: CheckoutInput,
  idempotencyKey: string,
): Promise<Order> {
  return request<Order>("/api/checkout", {
    method: "POST",
    headers: { "Idempotency-Key": idempotencyKey },
    body: JSON.stringify(input),
  });
}

export function listOrders(
  page = 1,
): Promise<{ items: Order[]; page: number; pageSize: number; total: number }> {
  return request<{
    items: Order[];
    page: number;
    pageSize: number;
    total: number;
  }>(`/api/orders?page=${page}`);
}

export function createProduct(input: ProductInput): Promise<Product> {
  return request<Product>("/api/admin/products", {
    method: "POST",
    body: JSON.stringify(input),
  });
}

export function editProduct(id: string, input: ProductInput): Promise<Product> {
  return request<Product>(`/api/admin/products/${encodeURIComponent(id)}`, {
    method: "PUT",
    body: JSON.stringify(input),
  });
}

export function getImageUrl(value: string): string {
  try {
    const url = new URL(value);
    return url.protocol === "https:"
      ? url.toString()
      : "/placeholder-product.svg";
  } catch {
    return "/placeholder-product.svg";
  }
}
