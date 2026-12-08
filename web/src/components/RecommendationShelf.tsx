'use client';

import { useCallback, useEffect, useState } from 'react';
import { Recommendation, request, storePath } from '@/lib/api';
import { useStore } from '@/components/StoreProvider';
import { ProductCard } from '@/components/ProductCard';

export function RecommendationShelf({ title, currentProductId }: { title: string; currentProductId?: string }) {
  const { sessionId, user, cartProductIds } = useStore();
  const [items, setItems] = useState<Recommendation[]>([]);
  const [loading, setLoading] = useState(true);
  const [failed, setFailed] = useState(false);
  const load = useCallback(async () => {
    if (!sessionId) return;
    setLoading(true); setFailed(false);
    try {
      const result = await request<{ items: Recommendation[] }>(storePath('/recommendations'), {
        method: 'POST', body: JSON.stringify({ sessionId, userId: user?.id ?? null, currentProductId: currentProductId ?? null, cartProductIds, limit: 8 }),
      });
      setItems(result.items);
    } catch { setFailed(true); }
    finally { setLoading(false); }
  }, [sessionId, user?.id, currentProductId, cartProductIds]);

  useEffect(() => { void load(); }, [load]);
  useEffect(() => {
    const update = () => void load();
    window.addEventListener('suggestions-updated', update);
    return () => window.removeEventListener('suggestions-updated', update);
  }, [load]);

  return <section className="section-block" aria-live="polite">
    <div className="section-heading"><div><p className="eyebrow">{title.toLowerCase().includes('trending') ? 'Good things, gaining momentum' : 'Picked for you'}</p><h2>{title}</h2></div></div>
    {loading ? <p className="state-message">Finding a few good matches…</p> : failed ? <div className="state-message"><p>Suggestions are temporarily unavailable.</p><button className="button button-outline" onClick={() => void load()}>Try again</button></div> : items.length === 0 ? <p className="state-message">No suggestions yet. Keep browsing and we’ll find your next favourite.</p> : <div className="product-grid">{items.map((item) => <div className="recommendation-item" key={item.product.id}><span className="reason-tag">{item.reason}</span><ProductCard product={item.product} /></div>)}</div>}
  </section>;
}
