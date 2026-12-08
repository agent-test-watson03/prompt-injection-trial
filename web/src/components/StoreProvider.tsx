'use client';

import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import { Cart, Product, RequestError, User, emitEvent, getCart, request, storePath } from '@/lib/api';

type GuestLine = { productId: string; quantity: number };
type StoreState = {
  user: User | null;
  sessionId: string;
  cart: Cart | null;
  guestCart: GuestLine[];
  cartCount: number;
  cartProductIds: string[];
  loadingUser: boolean;
  addItem: (product: Product, quantity?: number) => Promise<void>;
  removeItem: (productId: string) => Promise<void>;
  setQuantity: (productId: string, quantity: number) => Promise<void>;
  refresh: () => Promise<void>;
  signedIn: (user: User) => Promise<void>;
};

const StoreContext = createContext<StoreState | null>(null);
const GUEST_CART = 'smartstore.guest-cart';

function readGuestCart(): GuestLine[] {
  try { return JSON.parse(localStorage.getItem(GUEST_CART) || '[]') as GuestLine[]; } catch { return []; }
}

export function StoreProvider({ children }: { children: React.ReactNode }) {
  const [user, setUser] = useState<User | null>(null);
  const [sessionId, setSessionId] = useState('');
  const [cart, setCart] = useState<Cart | null>(null);
  const [guestCart, setGuestCart] = useState<GuestLine[]>([]);
  const [loadingUser, setLoadingUser] = useState(true);

  const refresh = useCallback(async () => {
    if (!sessionId) return;
    try {
      const currentUser = await request<User>(storePath('/auth/me'));
      setUser(currentUser);
      setCart(await getCart());
      setGuestCart([]);
    } catch (error) {
      if (!(error instanceof RequestError) || error.status !== 401) return;
      setUser(null);
      setCart(null);
      setGuestCart(readGuestCart());
    }
  }, [sessionId]);

  useEffect(() => {
    let id = localStorage.getItem('smartstore.session');
    if (!id) { id = crypto.randomUUID(); localStorage.setItem('smartstore.session', id); }
    setSessionId(id);
    setGuestCart(readGuestCart());
  }, []);

  useEffect(() => {
    if (!sessionId) return;
    void refresh().finally(() => setLoadingUser(false));
  }, [sessionId, refresh]);

  useEffect(() => {
    if (!sessionId) return;
    const source = new EventSource('/api/events/stream');
    const update = () => window.dispatchEvent(new Event('suggestions-updated'));
    source.addEventListener('recommendations', update);
    return () => source.close();
  }, [sessionId]);

  const addItem = useCallback(async (product: Product, quantity = 1) => {
    if (user) {
      await request(storePath('/cart/items'), { method: 'PUT', body: JSON.stringify({ productId: product.id, quantity }) });
      await refresh();
    } else {
      const next = [...readGuestCart()];
      const found = next.find(line => line.productId === product.id);
      if (found) found.quantity = Math.min(99, found.quantity + quantity);
      else next.push({ productId: product.id, quantity });
      localStorage.setItem(GUEST_CART, JSON.stringify(next));
      setGuestCart(next);
    }
    emitEvent('add_to_cart', product.id, sessionId, user?.id);
  }, [refresh, sessionId, user]);

  const removeItem = useCallback(async (productId: string) => {
    if (user) {
      await request(storePath(`/cart/items/${encodeURIComponent(productId)}`), { method: 'DELETE' });
      await refresh();
    } else {
      const next = readGuestCart().filter(line => line.productId !== productId);
      localStorage.setItem(GUEST_CART, JSON.stringify(next));
      setGuestCart(next);
    }
    emitEvent('remove_from_cart', productId, sessionId, user?.id);
  }, [refresh, sessionId, user]);

  const setQuantity = useCallback(async (productId: string, quantity: number) => {
    if (user) {
      await request(storePath('/cart/items'), { method: 'PUT', body: JSON.stringify({ productId, quantity }) });
      await refresh();
    } else {
      const next = readGuestCart().map(line => line.productId === productId ? { ...line, quantity } : line);
      localStorage.setItem(GUEST_CART, JSON.stringify(next));
      setGuestCart(next);
    }
  }, [refresh, user]);

  const signedIn = useCallback(async (nextUser: User) => {
    setUser(nextUser);
    const lines = readGuestCart();
    if (lines.length) await request(storePath('/cart/merge'), { method: 'POST', body: JSON.stringify({ items: lines }) });
    localStorage.removeItem(GUEST_CART);
    setGuestCart([]);
    await refresh();
  }, [refresh]);

  const cartCount = cart ? cart.items.reduce((count, item) => count + item.quantity, 0) : guestCart.reduce((count, item) => count + item.quantity, 0);
  const cartProductIds = useMemo(() => cart ? cart.items.map(item => item.product.id) : guestCart.map(item => item.productId), [cart, guestCart]);
  const value = useMemo(() => ({ user, sessionId, cart, guestCart, cartCount, cartProductIds, loadingUser, addItem, removeItem, setQuantity, refresh, signedIn }), [user, sessionId, cart, guestCart, cartCount, cartProductIds, loadingUser, addItem, removeItem, setQuantity, refresh, signedIn]);
  return <StoreContext.Provider value={value}>{children}</StoreContext.Provider>;
}

export function useStore() {
  const context = useContext(StoreContext);
  if (!context) throw new Error('StoreProvider is missing');
  return context;
}
