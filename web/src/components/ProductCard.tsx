'use client';

import Link from 'next/link';
import { Product, money } from '@/lib/api';
import { useStore } from '@/components/StoreProvider';
import { useState } from 'react';

export function ProductCard({ product }: { product: Product }) {
  const { addItem } = useStore();
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState('');
  async function add() {
    setBusy(true); setMessage('');
    try { await addItem(product); setMessage('Added to cart'); }
    catch { setMessage('Could not add this item. Try again.'); }
    finally { setBusy(false); }
  }
  return <article className="product-card">
    <Link className="product-image" href={`/products/${encodeURIComponent(product.id)}`}>
      <img src={product.imageUrl} alt="" loading="lazy" />
      <span className={product.stock > 0 ? 'stock stock-in' : 'stock stock-out'}>{product.stock > 0 ? 'In stock' : 'Sold out'}</span>
    </Link>
    <div className="product-card-copy">
      <p className="eyebrow">{product.categoryName}</p>
      <h3><Link href={`/products/${encodeURIComponent(product.id)}`}>{product.name}</Link></h3>
      <div className="product-card-bottom"><strong>{money(product.priceCents)}</strong><button className="button button-small" onClick={add} disabled={busy || product.stock < 1}>{busy ? 'Adding…' : 'Add'}</button></div>
      <span className="sr-only" aria-live="polite">{message}</span>
    </div>
  </article>;
}
