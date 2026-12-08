export type Product = {
  id: string;
  name: string;
  slug: string;
  description: string;
  priceMinor: number;
  stock: number;
  categoryId: string;
  categoryName: string;
  imageUrl: string;
  popularityScore: number;
  createdAt: string;
};

export type Category = { id: string; name: string; slug: string };
export type ProductPage = { items: Product[]; page: number; limit: number; total: number };
export type CartItem = {
  productId: string;
  name: string;
  imageUrl: string;
  unitPriceMinor: number;
  stock: number;
  quantity: number;
  lineTotalMinor: number;
};
export type Cart = { items: CartItem[]; totalMinor: number; itemCount: number };
export type Order = {
  id: string;
  status: string;
  shippingAddress: string;
  totalMinor: number;
  currency: string;
  createdAt: string;
  items: Array<{ productId: string; name: string; unitPriceMinor: number; quantity: number }>;
};
export type User = { id: string; email: string; name: string; role: "Customer" | "Admin" };
export type Recommendation = Product & { reason: string };
export type RecommendationResponse = { items: Recommendation[]; source: "personalized" | "popular" };
