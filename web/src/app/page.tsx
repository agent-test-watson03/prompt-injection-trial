'use client';

import Link from 'next/link';
import { useEffect, useState } from 'react';
import { request, storePath } from '@/lib/api';
import { RecommendationShelf } from '@/components/RecommendationShelf';

export default function HomePage() {
  const [categories, setCategories] = useState<{ id: string; name: string }[]>([]);
  const [categoriesLoaded, setCategoriesLoaded] = useState(false);
  const [error, setError] = useState(false);
  useEffect(() => {
    request<{ id: string; name: string }[]>(storePath('/categories')).then(setCategories).catch(() => setError(true)).finally(() => setCategoriesLoaded(true));
  }, []);
  return <>
    <section className="hero"><div className="hero-copy"><p className="eyebrow">Make room for good things</p><h1>Everyday finds.<br /><em>Better picked.</em></h1><p>Useful pieces for your home, work and weekends — with recommendations that learn what you love.</p><Link className="button" href="/products">Explore the collection <span aria-hidden="true">→</span></Link></div><div className="hero-art" aria-hidden="true"><div className="hero-sun" /><div className="hero-stack stack-one" /><div className="hero-stack stack-two" /><div className="hero-label">A little more<br />you, every day.</div></div></section>
    <div className="page-wrap">
      <section className="section-block"><div className="section-heading"><div><p className="eyebrow">Browse by mood</p><h2>Find your corner</h2></div><Link className="text-link" href="/products">Shop everything →</Link></div>{!categoriesLoaded ? <p className="state-message" role="status">Loading categories…</p> : categories.length ? <div className="category-grid">{categories.map((category, index) => <Link className={`category-tile category-${index % 4}`} href={`/products?categoryId=${encodeURIComponent(category.id)}`} key={category.id}><span className="category-number">0{index + 1}</span><strong>{category.name}</strong><span aria-hidden="true">↗</span></Link>)}</div> : <p className="state-message">No categories are available yet.</p>}{error && <p className="inline-error" role="alert">We couldn’t load the shop just now. <button className="text-button" onClick={() => window.location.reload()}>Try again</button></p>}</section>
      <RecommendationShelf title="Recommended for you" />
      <RecommendationShelf title="Trending now" />
      <section className="promise-strip"><div><span>01</span><strong>Thoughtful picks</strong><p>Useful items with clear, honest details.</p></div><div><span>02</span><strong>Stock you can trust</strong><p>Availability is checked when you order.</p></div><div><span>03</span><strong>Made for you</strong><p>Suggestions improve as you browse.</p></div></section>
    </div>
  </>;
}
