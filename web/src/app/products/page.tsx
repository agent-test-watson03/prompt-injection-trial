'use client';

import Link from 'next/link';
import { FormEvent, useCallback, useEffect, useRef, useState } from 'react';
import { emitEvent, ProductPage, request, storePath } from '@/lib/api';
import { useStore } from '@/components/StoreProvider';
import { ProductCard } from '@/components/ProductCard';

type Category = { id: string; name: string };

export default function ProductsPage() {
  const { sessionId, user } = useStore();
  const [categories, setCategories] = useState<Category[]>([]);
  const [search, setSearch] = useState('');
  const [categoryId, setCategoryId] = useState('');
  const [minPrice, setMinPrice] = useState('');
  const [maxPrice, setMaxPrice] = useState('');
  const [sort, setSort] = useState('featured');
  const [page, setPage] = useState(1);
  const [data, setData] = useState<ProductPage | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const filters = useRef({ search, categoryId, minPrice, maxPrice, sort });
  filters.current = { search, categoryId, minPrice, maxPrice, sort };
  const currentPage = useRef(page);
  currentPage.current = page;

  useEffect(() => {
    const params = new URLSearchParams(window.location.search);
    setSearch(params.get('q') || ''); setCategoryId(params.get('categoryId') || ''); setMinPrice(params.get('minPrice') || ''); setMaxPrice(params.get('maxPrice') || ''); setSort(params.get('sort') || 'featured');
    request<Category[]>(storePath('/categories')).then(setCategories).catch(() => setError('Categories could not be loaded.'));
  }, []);

  const load = useCallback(async (nextPage?: number, clearFilters = false) => {
    setLoading(true); setError('');
    const query = clearFilters ? { search: '', categoryId: '', minPrice: '', maxPrice: '', sort: 'featured' } : filters.current;
    const targetPage = nextPage ?? currentPage.current;
    const params = new URLSearchParams({ page: String(targetPage), pageSize: '12', sort: query.sort });
    if (query.search.trim()) params.set('q', query.search.trim());
    if (query.categoryId) params.set('categoryId', query.categoryId);
    if (query.minPrice) params.set('minCents', String(Math.round(Number(query.minPrice) * 100)));
    if (query.maxPrice) params.set('maxCents', String(Math.round(Number(query.maxPrice) * 100)));
    try {
      const result = await request<ProductPage>(storePath(`/products?${params}`));
      setData(result); setPage(targetPage);
      if (query.search.trim() && result.items[0] && sessionId) emitEvent('search', result.items[0].id, sessionId, user?.id);
    } catch { setError('We couldn’t load these products. Check your filters and try again.'); }
    finally { setLoading(false); }
  }, [sessionId, user]);

  useEffect(() => { if (sessionId) void load(1); }, [sessionId, load]);

  function submit(event: FormEvent) {
    event.preventDefault();
    const params = new URLSearchParams();
    if (search.trim()) params.set('q', search.trim());
    if (categoryId) params.set('categoryId', categoryId);
    if (minPrice) params.set('minPrice', minPrice);
    if (maxPrice) params.set('maxPrice', maxPrice);
    if (sort !== 'featured') params.set('sort', sort);
    const query = params.toString();
    window.history.replaceState(null, '', `/products${query ? `?${query}` : ''}`);
    void load(1);
  }

  return <div className="page-wrap">
    <header className="page-heading"><p className="eyebrow">The collection</p><h1>Find your next favourite.</h1><p>Good things, ready for wherever life takes you.</p></header>
    <form className="filters" onSubmit={submit}>
      <div className="field search-field"><label htmlFor="product-search">Search products</label><input id="product-search" value={search} onChange={event => setSearch(event.target.value)} placeholder="Try ‘wireless’ or ‘home’" /></div>
      <div className="field"><label htmlFor="category">Category</label><select id="category" value={categoryId} onChange={event => setCategoryId(event.target.value)}><option value="">All categories</option>{categories.map(category => <option key={category.id} value={category.id}>{category.name}</option>)}</select></div>
      <div className="field"><label htmlFor="min-price">Min price ($)</label><input id="min-price" type="number" min="0" step="0.01" value={minPrice} onChange={event => setMinPrice(event.target.value)} /></div>
      <div className="field"><label htmlFor="max-price">Max price ($)</label><input id="max-price" type="number" min="0" step="0.01" value={maxPrice} onChange={event => setMaxPrice(event.target.value)} /></div>
      <div className="field"><label htmlFor="sort">Sort by</label><select id="sort" value={sort} onChange={event => setSort(event.target.value)}><option value="featured">Featured</option><option value="price_asc">Price: low to high</option><option value="price_desc">Price: high to low</option><option value="newest">Newest</option></select></div>
      <button className="button" type="submit">Apply filters</button>
    </form>
    {loading ? <p className="state-message" role="status">Loading products…</p> : error ? <div className="state-message" role="alert"><p>{error}</p><button className="button button-outline" onClick={() => void load()}>Try again</button></div> : !data || data.items.length === 0 ? <div className="state-message"><p>No products match those filters.</p><button className="text-button" onClick={() => { setSearch(''); setCategoryId(''); setMinPrice(''); setMaxPrice(''); setSort('featured'); void load(1, true); }}>Clear filters</button></div> : <>
      <div className="shop-topline"><p className="result-summary">Showing {data.items.length} of {data.total} finds</p><Link className="text-link" href="/cart">View your bag →</Link></div>
      <div className="product-grid">{data.items.map(product => <ProductCard key={product.id} product={product} />)}</div>
      <nav className="pagination" aria-label="Product pages"><button className="button button-outline" disabled={page <= 1} onClick={() => void load(page - 1)}>Previous</button><span>Page {data.page} of {Math.max(data.pages, 1)}</span><button className="button button-outline" disabled={page >= data.pages} onClick={() => void load(page + 1)}>Next</button></nav>
    </>}
  </div>;
}
