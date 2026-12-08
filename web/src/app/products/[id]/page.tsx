'use client';

import Link from 'next/link';
import { FormEvent, useEffect, useState } from 'react';
import { useParams } from 'next/navigation';
import { Product, emitEvent, getProduct, money } from '@/lib/api';
import { useStore } from '@/components/StoreProvider';
import { RecommendationShelf } from '@/components/RecommendationShelf';

export default function ProductPageView() {
  const params = useParams<{ id: string }>();
  const id = decodeURIComponent(params.id);
  const { addItem, sessionId, user } = useStore();
  const [product, setProduct] = useState<Product | null>(null);
  const [quantity, setQuantity] = useState(1);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');
  useEffect(() => {
    getProduct(id).then(item => { setProduct(item); if (sessionId) emitEvent('view', item.id, sessionId, user?.id); }).catch(() => setError('This product is unavailable. It may have been removed.')).finally(() => setLoading(false));
  }, [id, sessionId, user?.id]);
  async function submit(event: FormEvent) {
    event.preventDefault();
    if (!product) return;
    setMessage('');
    try { await addItem(product, quantity); setMessage('Added to your bag.'); }
    catch { setMessage('We couldn’t add this item. Check the available stock and try again.'); }
  }
  if (loading) return <div className="page-wrap"><p className="state-message" role="status">Loading product…</p></div>;
  if (error || !product) return <div className="page-wrap"><div className="state-message" role="alert">{error || 'Product not found.'}<p><Link className="text-link" href="/products">Return to the collection →</Link></p></div></div>;
  return <div className="page-wrap">
    <nav className="breadcrumb" aria-label="Breadcrumb"><Link href="/products">Shop</Link><span aria-hidden="true"> / </span><Link href={`/products?categoryId=${encodeURIComponent(product.categoryId)}`}>{product.categoryName}</Link></nav>
    <section className="detail-layout"><div className="detail-image"><img src={product.imageUrl} alt={`${product.name} product illustration`} /></div><div className="detail-copy"><p className="eyebrow">{product.categoryName}</p><h1>{product.name}</h1><p className="detail-price">{money(product.priceCents)}</p><p>{product.description}</p><p className="stock-detail" aria-live="polite">{product.stock > 0 ? `${product.stock} available` : 'Currently out of stock'}</p><form className="detail-buy" onSubmit={submit}><label className="sr-only" htmlFor="quantity">Quantity</label><input id="quantity" type="number" min="1" max={Math.min(product.stock, 99)} value={quantity} onChange={event => setQuantity(Math.max(1, Number(event.target.value)))} disabled={product.stock < 1} /><button className="button" disabled={product.stock < 1}>Add to bag</button></form><p className="form-success" role="status" aria-live="polite">{message}</p></div></section>
    <RecommendationShelf title="You may also like" currentProductId={product.id} />
  </div>;
}
