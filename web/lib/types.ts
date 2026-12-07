export type Category = {
  id: string;
  name: string;
  slug: string;
};

export type Product = {
  id: string;
  name: string;
  description: string;
  categoryId: string;
  category: string;
  priceMinor: number;
  stock: number;
  imageUrl: string;
};

export type ProductPage = {
  items: Product[];
  page: number;
  pageSize: number;
  total: number;
};

export type CartLine = {
  productId: string;
  name: string;
  imageUrl: string;
  unitPriceMinor: number;
  quantity: number;
  stock: number;
};

export type Cart = {
  items: CartLine[];
  totalMinor: number;
};

export type OrderLine = {
  productId: string;
  name: string;
  unitPriceMinor: number;
  quantity: number;
};

export type Order = {
  id: string;
  status: string;
  totalMinor: number;
  createdAt: string;
  addressName: string;
  addressLine1: string;
  addressLine2: string;
  city: string;
  region: string;
  postalCode: string;
  items: OrderLine[];
};

export type User = {
  id: string;
  email: string;
  role: "Customer" | "Admin";
};

export type Recommendation = {
  product: Product;
  reason: string;
  score: number;
};

export type CheckoutInput = {
  addressName: string;
  addressLine1: string;
  addressLine2: string;
  city: string;
  region: string;
  postalCode: string;
  paymentOutcome: "success" | "failure";
};

export type ProductInput = {
  name: string;
  description: string;
  categoryId: string;
  priceMinor: number;
  stock: number;
  imageUrl: string;
};
