'use client';

import Link from 'next/link';
import { useEffect, useMemo, useState } from 'react';
import { CartLine, getProduct, money, Product } from '@/lib/api';
import { useStore } from '@/components/StoreProvider';

export default function CartPage() {
  const { user, cart, guestCart, cartCount, loadingUser, removeItem, setQuantity } = useStore();
  const [guestProducts, setGuestProducts] = useState<Record<string, Product>>({});
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  useEffect(() => {
    if (loadingUser) return;
    if (user) { setLoading(false); return; }
    Promise.all(guestCart.map(line => getProduct(line.productId).then(product => [line.productId, product] as const).catch(() => null)))
      .then(entries => setGuestProducts(Object.fromEntries(entries.filter((entry): entry is readonly [string, Product] => entry !== null))))
      .finally(() => setLoading(false));
  }, [user, loadingUser, guestCart]);
  const guestLines = useMemo(() => guestCart.flatMap(line => {
    const product = guestProducts[line.productId];
    return product ? [{ product, quantity: line.quantity, lineTotalCents: product.priceCents * line.quantity }] : [];
  }), [guestCart, guestProducts]);
  const lines: CartLine[] = user ? cart?.items ?? [] : guestLines;
  const total = user ? cart?.totalCents ?? 0 : guestLines.reduce((sum, line) => sum + line.lineTotalCents, 0);

  async function updateQuantity(productId: string, value: number) {
    try { await setQuantity(productId, Math.max(1, Math.min(99, value))); setError(''); }
    catch { setError('That quantity is above available stock.'); }
  }
  async function remove(productId: string) {
    try { await removeItem(productId); setError(''); }
    catch { setError('We couldn’t update your bag. Try again.'); }
  }

  if (loadingUser || loading) return <div className="content-narrow"><p className="state-message" role="status">Loading your bag…</p></div>;
  return <div className="content-narrow"><p className="eyebrow">Your picks</p><h1>Your bag</h1><p className="intro">{cartCount ? `${cartCount} item${cartCount === 1 ? '' : 's'} ready when you are.` : 'A few good things can start here.'}</p>
    {error && <p className="form-error" role="alert">{error}</p>}
    {lines.length === 0 ? <div className="state-message"><p>Your bag is empty for now.</p><Link className="button" href="/products">Explore the collection</Link></div> : <>
      <div className="cart-list">{lines.map(line => <article className="cart-line" key={line.product.id}><Link href={`/products/${encodeURIComponent(line.product.id)}`}><img src={line.product.imageUrl} alt="" /></Link><div><h3><Link href={`/products/${encodeURIComponent(line.product.id)}`}>{line.product.name}</Link></h3><p>{money(line.product.priceCents)} each · {line.product.stock} in stock</p><strong>{money(line.lineTotalCents)}</strong></div><div className="cart-line-actions"><label className="sr-only" htmlFor={`qty-${line.product.id}`}>Quantity for {line.product.name}</label><input id={`qty-${line.product.id}`} type="number" min="1" max="99" value={line.quantity} onChange={event => void updateQuantity(line.product.id, Number(event.target.value))} /><button className="remove-button" onClick={() => void remove(line.product.id)}>Remove</button></div></article>)}</div>
      <div className="cart-total"><span>Subtotal</span><span>{money(total)}</span></div>
      <div className="cart-buttons"><Link className="button button-outline" href="/products">Keep shopping</Link>{user ? <Link className="button" href="/checkout">Continue to checkout</Link> : <Link className="button" href="/login?next=%2Fcart">Sign in to checkout</Link>}</div>
    </>}
  </div>;
}
